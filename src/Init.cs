using Application = Autodesk.AutoCAD.ApplicationServices.Application;

// 程序集入口注册：AutoCAD 在加载（NETLOAD / 启动组 / Application Bundle）时
// 会自动实例化 Init 并调用 Initialize()/Terminate()，无需手动干预。
[assembly: ExtensionApplication(typeof(GeneralFilterForACAD.src.Init))]

namespace GeneralFilterForACAD.src
{
    /// <summary>
    /// 自动加载和初始化类，如果不需要自动加载和初始化，可以删除本文件或将本文件代码全部注释
    /// </summary>
    public class Init : AutoLoad
    {
        public override void Initialize()
        {
            var cmd = new Command();
            cmd.Process();
#if NET48
            // 向 AcadEventManager 注册事件（CommandWillStart 等）
            // 务必在 AcadEventManager 的 IExtensionApplication 初始化之后调用
            EventManager.RegisterEvent(
                typeof(Command).Namespace!,
                AutoCADEvent.CommandWillStart,
                (CommandEventHandler)Command.OnCommandWillStart);
#endif
            Env.Print("loading...");
            // 如果需要将程序的目录加入信任路径，将下行代码取消注释
            // AppendSupportPath(CurrentDirectory.FullName);
        }

        public override void Terminate()
        {
#if NET48
            // 通过 EventManager 注销本插件注册的所有事件
            EventManager.UnregisterAll(typeof(Command).Namespace!);
#endif
        }
    }
}