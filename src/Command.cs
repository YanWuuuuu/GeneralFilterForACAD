using Autodesk.AutoCAD.DatabaseServices;

[assembly: CommandClass(typeof(GeneralFilterForACAD.src.Command))]

namespace GeneralFilterForACAD.src
{
    public static class Core
    {
        // 文件路径 -> 索引
        private static readonly Dictionary<string, int> _pathToIndex = new();

        // 索引 -> 文件路径（用于反向查找）
        private static readonly Dictionary<int, string> _indexToPath = new();

        // 索引 -> 该文档中的图元集合
        private static readonly Dictionary<int, List<ObjectId>> _entityTable = new();

        private static int _nextIndex = 0;
        public static IDictionary<string, int> PathToIndex => _pathToIndex;
        public static IDictionary<int, string> IndexToPath => _indexToPath;
        public static IDictionary<int, List<ObjectId>> EntityTable => _entityTable;

        public static void RegApp()
        {
            using DBTrans trans = new();
            string appName = nameof(GeneralFilterForACAD);
            var regAppTable = trans.RegAppTable;
            if (!regAppTable.Has(appName))
            {
                RegAppTableRecord regAppRec = new RegAppTableRecord();
                regAppTable.Add(appName);
            }
        }

        public static void RegApp(object obj)
        {
            using DBTrans trans = new();
            string appName = nameof(obj);
            var regAppTable = trans.RegAppTable;
            if (!regAppTable.Has(appName))
            {
                RegAppTableRecord regAppRec = new RegAppTableRecord();
                regAppTable.Add(appName);
            }
        }

        public static void ClearAllData()
        {
            _pathToIndex.Clear();
            _indexToPath.Clear();
            _entityTable.Clear();
            _nextIndex = 0;
        }

        /// <summary>
        /// 获取文档对应的索引，如果不存在则自动分配新索引
        /// </summary>
        public static int GetOrAddIndex(Document doc)
        {
            string path = doc.Database.Filename;
            if (_pathToIndex.TryGetValue(path, out int index))
                return index;

            // 分配新索引
            index = _nextIndex++;
            _pathToIndex[path] = index;
            _indexToPath[index] = path;

            _entityTable[index] = new List<ObjectId>();
            return index;
        }

        /// <summary>
        /// 根据索引获取文档路径
        /// </summary>
        public static string GetPath(int index)
        {
            _indexToPath.TryGetValue(index, out string path);
            return path;
        }

        /// <summary>
        /// 向指定文档的图元列表中添加 ObjectId
        /// </summary>
        public static void AddEntity(int docIndex, ObjectId entityId)
        {
            if (_entityTable.TryGetValue(docIndex, out var list))
                list.Add(entityId);
            else
                throw new KeyNotFoundException($"文档索引 {docIndex} 不存在");
        }

        /// <summary>
        /// 订阅切换文档事件，当文档关闭时，可选择清理该文档的所有数据
        /// 在Command中调用时添加数据，不能把添加数据的逻辑放在事件监听里，会浪费内存
        /// </summary>
        public static bool RemoveDocument(Document doc)
        {
            // 需要写在try里面，因为切主页会触发事件监听，没documents时会抛异常
            try
            {
                string path = doc.Database.Filename;
                if (_pathToIndex.TryGetValue(path, out int index))
                {
                    _pathToIndex.Remove(path);
                    _indexToPath.Remove(index);
                    _entityTable.Remove(index);
                    // 注意：此处未回收索引，如有需要可维护空闲列表
                    // 但通常不需要回收索引，因为它只是一个整数，内存占用很小，且回收逻辑会增加复杂性
                    return true;
                }
                return false;
            }
            // 不要用CAD的Editor抛异常，或者只在DebugVersion用，因为不确定它在什么时候注销
            catch (Exception _)
            {
#if Debug

#endif
                return false;
            }
        }

        public enum FilterType
        {
            EntityFilter,
            ColorFilter,
            LayerFilter,
            LinetypeFilter,
            BlockFilter,
            XdataFilter
        }

        public static List<ObjectId> Filter(List<ObjectId> Selection, List<ObjectId> Reference, FilterType filterType)
        {
            var result = new List<ObjectId>();
            switch (filterType)
            {
                case FilterType.EntityFilter:
                    result = FilterByEntity(Selection, Reference);
                    break;
                case FilterType.LayerFilter:
                    result = FilterByLayer(Selection, Reference);
                    break;
                case FilterType.BlockFilter:
                    result = FilterByBlock(Selection, Reference);
                    break;
                case FilterType.ColorFilter:
                    result = FilterByColor(Selection, Reference);
                    break;
                case FilterType.LinetypeFilter:
                    result = FilterByLinetype(Selection, Reference);
                    break;
                case FilterType.XdataFilter:
                    result = FilterByXdata(Selection, Reference);
                    break;
            }
            return result;
        }

        private static List<ObjectId> FilterByEntity(List<ObjectId> Selection, List<ObjectId> Reference)
        {
            // 剪枝
            if (Reference.Count == 0)
            {
                return new List<ObjectId>();
            }

            HashSet<string> refList = new();
            foreach (var entity in Reference)
            {
                // 块参照要用专门定义的过滤器，通过块名过滤，而不是通过图元类型过滤
                // 这里通过反射获取的图元类型已经能获取到自定义图元，所以不需要特殊处理块参照
                if (entity.ObjectClass.DxfName == "INSERT") continue;
                refList.Add(entity.ObjectClass.DxfName);
            }

            // 剪枝
            if (refList.Count == 1)
            {
                Selection.RemoveAll(entity => entity.ObjectClass.DxfName != refList.First());
                return Selection;
            }

            List<ObjectId> result = new();
            foreach (var entity in Selection)
            {
                if (refList.Contains(entity.ObjectClass.DxfName))
                {
                    result.Add(entity);
                }
            }

            return result;
        }

        private static List<ObjectId> FilterByLayer(List<ObjectId> Selection, List<ObjectId> Reference)
        {
            // 剪枝
            if (Reference.Count == 0)
            {
                return new List<ObjectId>();
            }

            //需要事务获取图元的图层信息
            using DBTrans trans = new();
            HashSet<ObjectId> refList = new();
            foreach (var entity in Reference)
            {
                // 0层是默认层，有特殊意义，过滤掉它
                if (trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LayerId.ToString() == "0") continue;
                refList.Add(trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LayerId);
            }
            // 剪枝
            if (refList.Count == 1)
            {
                Selection.RemoveAll(entity => trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LayerId != refList.First());
                return Selection;
            }
            List<ObjectId> result = new();
            foreach (var entity in Selection)
            {
                if (refList.Contains(trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LayerId))
                {
                    result.Add(entity);
                }
            }
            return result;
        }

        private static List<ObjectId> FilterByLinetype(List<ObjectId> Selection, List<ObjectId> Reference)
        {
            if (Reference.Count == 0)
            {
                return new List<ObjectId>();
            }

            using DBTrans trans = new();
            HashSet<ObjectId> refList = new();
            foreach (var entity in Reference)
            {
                refList.Add(trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LinetypeId);
            }

            if (refList.Count == 1)
            {
                Selection.RemoveAll(entity => trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LinetypeId != refList.First());
                return Selection;
            }

            List<ObjectId> result = new();
            foreach (var entity in Selection)
            {
                if (refList.Contains(trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LinetypeId))
                {
                    result.Add(entity);
                }
            }
            return result;
        }

        private static List<ObjectId> FilterByColor(List<ObjectId> Selection, List<ObjectId> Reference)
        {
            if (Reference.Count == 0)
            {
                return new List<ObjectId>();
            }

            using DBTrans trans = new();
            HashSet<int> refList = new();
            // 需要跳过真色彩(R,G,B)，只需处理ACI颜色索引
            foreach (var entity in Reference)
            {
                // "256"颜色是随层，此时需要反射图层颜色而非图元颜色
                if (trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).LayerId.ToString() == "0") continue;
                var colorIndex = trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).ColorIndex;
                if (colorIndex != 256)
                {
                    refList.Add(colorIndex);
                }
                else
                {
                    var layerId = trans.GetObject<Entity>(entity, OpenMode.ForRead).LayerId;
                    refList.Add(trans.GetObject<LayerTableRecord>(layerId, OpenMode.ForRead).Color.ColorIndex);
                }
            }

            // 剪枝
            if (refList.Count == 1)
            {
                Selection.RemoveAll(entity =>
                {
                    var colorIndex = trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).ColorIndex;
                    if (colorIndex != 256)
                    {
                        return colorIndex != refList.First();
                    }
                    var layerId = trans.GetObject<Entity>(entity, OpenMode.ForRead).LayerId;
                    return trans.GetObject<LayerTableRecord>(layerId, OpenMode.ForRead).Color.ColorIndex != refList.First();
                });
                return Selection;
            }

            List<ObjectId> result = new();
            foreach (var entity in Selection)
            {
                var colorIndex = trans.GetObject<Entity>(entity, openMode: OpenMode.ForRead).ColorIndex;
                if (colorIndex != 256)
                {
                    if (refList.Contains(colorIndex))
                    {
                        result.Add(entity);
                    }
                }
                else
                {
                    var layerId = trans.GetObject<Entity>(entity, OpenMode.ForRead).LayerId;
                    if (refList.Contains(trans.GetObject<LayerTableRecord>(layerId, OpenMode.ForRead).Color.ColorIndex))
                    {
                        result.Add(entity);
                    }
                }
            }
            return result;
        }

        private static List<ObjectId> FilterByBlock(List<ObjectId> Selection, List<ObjectId> Reference)
        {
            //滤掉非块
            Selection.RemoveAll(ent => ent.ObjectClass.DxfName != "INSERT");
            Reference.RemoveAll(ent => ent.ObjectClass.DxfName != "INSERT");
            if (Reference.Count == 0)
            {
                return new List<ObjectId>();
            }

            using DBTrans trans = new();

            HashSet<string> refList = new();
            foreach (var entity in Reference)
            {
                if (trans.GetObject<BlockReference>(entity, OpenMode.ForRead) is BlockReference blockRef)
                {
                    refList.Add(blockRef.Name);
                }
            }

            if (refList.Count == 1)
            {
                Selection.RemoveAll(entity =>
                {
                    var blockRef = trans.GetObject<BlockReference>(entity, OpenMode.ForRead);
                    return blockRef.Name != refList.First();
                });
                return Selection;
            }
            else
            {
                return Selection
                    .Where(entity => trans.GetObject<BlockReference>(entity, OpenMode.ForRead) is BlockReference blockRef
                        && refList.Contains(blockRef.Name))
                    .ToList();
            }
        }
        
        public static List<ObjectId> FilterByXdata(List<ObjectId> Selection, List<ObjectId> Reference)
        {
            if (Reference.Count == 0)
            {
                return new List<ObjectId>();
            }

            using DBTrans trans = new();

            // 确保注册表存在
            if (!trans.RegAppTable.Has(nameof(GeneralFilterForACAD))) Core.RegApp();

            // 收集参考图元中的所有 XData 字符串
            HashSet<string> refStrings = new();
            foreach (var objectId in Reference)
            {
                var ent = trans.GetObject<Entity>(objectId, OpenMode.ForRead);
                var xData = ent.GetXDataForApplication(nameof(GeneralFilterForACAD));
                if (xData is null) continue;
                foreach (var tv in xData.AsArray())
                {
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString)
                    {
                        refStrings.Add(tv.Value.ToString());
                    }
                }
            }

            if (refStrings.Count == 0)
            {
                return new List<ObjectId>();
            }

            // 选择集剪枝：无 XData 或 XData 不匹配的移除
            Selection.RemoveAll(objId =>
            {
                var ent = trans.GetObject<Entity>(objId, OpenMode.ForRead);
                var xData = ent.GetXDataForApplication(nameof(GeneralFilterForACAD));
                if (xData is null) return true;
                foreach (var tv in xData.AsArray())
                {
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString &&
                        refStrings.Contains(tv.Value.ToString()))
                    {
                        return false; // 匹配到，保留
                    }
                }
                return true; // 无匹配，移除
            });
            return Selection;
        }
    }
    public class Command
    {
        /// <summary>缓存的预选集，由 EventManager(CommandWillStart) 捕获</summary>
        private static ObjectId[]? _cachedSelection;

        /// <summary>本插件注册的命令名集合（反射扫描 [CommandMethod]）</summary>
        private static HashSet<string>? _commandNames;
        private static HashSet<string> CommandNames
        {
            get
            {
                if (_commandNames is null)
                {
                    _commandNames = new HashSet<string>(
                        typeof(Command).GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .SelectMany(m => m.GetCustomAttributes(typeof(CommandMethodAttribute), false)
                                .Cast<CommandMethodAttribute>())
                            .Select(attr => attr.GlobalName ?? attr.GroupName)
                            .Where(name => !string.IsNullOrEmpty(name)),
                        StringComparer.OrdinalIgnoreCase);
                }
                return _commandNames;
            }
        }

        static Command()
        {
            // 事件注册移至 Init.Initialize() 中通过 EventManager 完成
            // 确保在 AcadEventManager 的 IExtensionApplication 初始化之后才调用
        }

        /// <summary>
        /// CommandWillStart 事件处理器：在本插件命令启动时捕获当前预选集。
        /// 由 AcadEventManager 的 Rx 流统一调度，无需自实现事件订阅。
        /// </summary>
        internal static void OnCommandWillStart(object sender, CommandEventArgs e)
        {
            try
            {
                if (CommandNames.Contains(e.GlobalCommandName))
                {
                    using DBTrans trans = new();
                    var implied = trans.Editor.SelectImplied();
                    if (implied.Status == PromptStatus.OK && implied.Value != null)
                    {
                        _cachedSelection = implied.Value.GetObjectIds();
                    }
                    else
                    {
                        _cachedSelection = new ObjectId[0];
                    }
                }
            }
            catch { }
        }

        /// <summary>
        ///  获取候选选择集。
        ///  优先级：实时预选集 > 命令链缓存 > 用户手动选择。
        ///  返回的 ObjectId[] 保证不为 null（无选择时返回空数组）。
        /// </summary>
        private static ObjectId[] AcquireSelection(DBTrans trans, string promptMessage)
        {
            // 1. 尝试直接读取当前预选集（最实时，不依赖事件缓存）
            var implied = trans.Editor.SelectImplied();
            if (implied.Status == PromptStatus.OK && implied.Value != null && implied.Value.Count > 0)
            {
                var ids = implied.Value.GetObjectIds();
                // 清空临时高亮，避免干扰后续交互
                trans.Editor.SetImpliedSelection(new ObjectId[0]);
                return ids;
            }

            // 2. 使用命令链缓存（事件捕获的预选集）
            if (_cachedSelection is { Length: > 0 })
            {
                // 还原缓存到编辑器，让后续 SetImpliedSelection 可感知
                trans.Editor.SetImpliedSelection(_cachedSelection);
                // 此时再用 SelectImplied 读取一遍
                implied = trans.Editor.SelectImplied();
                trans.Editor.SetImpliedSelection(new ObjectId[0]);
                if (implied.Status == PromptStatus.OK && implied.Value != null)
                {
                    return implied.Value.GetObjectIds();
                }
            }

            // 3. 让用户手动选择
            trans.Editor.WriteMessage($"\n{promptMessage}");
            PromptSelectionOptions targetPrompt = new PromptSelectionOptions
            {
                MessageForAdding = promptMessage,
                AllowDuplicates = true
            };
            var selResult = trans.Editor.GetSelection(targetPrompt);
            if (selResult.Status != PromptStatus.OK)
            {
                return new ObjectId[0];
            }
            return selResult.Value.GetObjectIds();
        }

        public void Process()
        {
            // 事件注册已移至静态构造函数中通过 EventManager 完成
        }

        /// <summary>
        /// 执行过滤命令的核心流程，统一了所有过滤命令的逻辑。
        /// </summary>
        private static void ExecuteFilterCommand(
            string targetPromptText,
            string filterPromptText,
            Core.FilterType filterType)
        {
            using DBTrans trans = new();

            // 获取待过滤的目标选择集
            var selectionIds = AcquireSelection(trans, targetPromptText);
            if (selectionIds.Length == 0) return;

            // 请用户选择参考图元
            trans.Editor.WriteMessage($"\n{filterPromptText}");
            PromptSelectionOptions filterPrompt = new PromptSelectionOptions
            {
                MessageForAdding = filterPromptText,
                AllowDuplicates = false
            };
            var filterRef = trans.Editor.GetSelection(filterPrompt);
            if (filterRef.Status != PromptStatus.OK) return;

            // 执行过滤
            var result = Core.Filter(
                selectionIds.ToList(),
                filterRef.Value.GetObjectIds().ToList(),
                filterType);

            // 设置过滤结果为高亮选择集，方便用户确认/下一步操作
            trans.Document!.Editor.SetImpliedSelection(result.ToArray());
            trans.Editor.SelectImplied();

            // 清除命令链缓存，避免影响下一个命令
            _cachedSelection = null;
        }

        [CommandMethod("EF")]
        public static void EntityFilter()
        {
            ExecuteFilterCommand(
                "选择图元进行过滤",
                "选择类型参考图元",
                Core.FilterType.EntityFilter);
        }

        [CommandMethod("XF")]
        public static void LayerFilter()
        {
            ExecuteFilterCommand(
                "选择图元进行过滤",
                "选择图层参考图元",
                Core.FilterType.LayerFilter);
        }

        [CommandMethod("CF")]
        public static void ColorFilter()
        {
            ExecuteFilterCommand(
                "选择图元进行过滤",
                "选择颜色参考图元",
                Core.FilterType.ColorFilter);
        }

        [CommandMethod("BF")]
        public static void BlockFilter()
        {
            ExecuteFilterCommand(
                "选择图元进行过滤",
                "选择块参考图元",
                Core.FilterType.BlockFilter);
        }

        [CommandMethod("LF")]
        public static void LinetypeFilter()
        {
            ExecuteFilterCommand(
                "选择图元进行过滤",
                "选择线型参考图元",
                Core.FilterType.LinetypeFilter);
        }

        [CommandMethod("XAD")]
        public static void AddXdataToEntity()
        {
            using DBTrans trans = new();
            var ed = trans.Editor;

            PromptSelectionOptions targetPrompt = new PromptSelectionOptions
            {
                MessageForAdding = "选择要追加跟踪数据的图元",
            };

            // 使用统一获取选择集的方法
            var selectedIds = AcquireSelection(trans, "选择要追加跟踪数据的图元");
            if (selectedIds.Length == 0) return;

            var data = ed.GetString("\n输入要添加的跟踪数据：").StringResult;

            Core.RegApp();
            var regAppId = trans.RegAppTable.Add(nameof(GeneralFilterForACAD));
            XDataList xDataList = new();
            // 首先必须添加应用程序名（组码 1001）
            xDataList.Add(new TypedValue((int)DxfCode.ExtendedDataRegAppName, nameof(GeneralFilterForACAD)));

            // 然后添加实际的自定义数据（组码范围 1000~1071）;ExtendedDataAsciiString必须小于256字符
            xDataList.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, data));

            foreach (var objId in selectedIds)
            {
                try
                {
                    // 这个东西太逆天了，你必须用哈希表，否则如果重复插入
                    // TypedValue((int)DxfCode.ExtendedDataRegAppName, nameof(GeneralFilterForACAD)
                    // 会清除该注册的程序集之前添加的TypeValue;此应用程序的扩展数据是从(1000,nameof(yourAppName))开始
                    // 至下一个(1000,nameof(otherAppName))
                    // 你要添加的XData必须在(1000,nameof(yourAppName))之后
                    var ent = trans.GetObject<Entity>(objId, OpenMode.ForWrite);
                    if (ent.XData is null) {
                        ent.XData = new ResultBuffer(xDataList.ToArray());
                    }
                    else
                    {
                        // 此处调的是ACAD的api,没有用IFox的实现
                        HashSet<TypedValue> tmpList = new (ent.GetXDataForApplication(nameof(GeneralFilterForACAD)).AsArray());
                        foreach(var typeValue in xDataList) tmpList.Add(typeValue);
                        // 这个赋值操作不会覆盖其他程序集的扩展数据
                        // 因为在api内部实现中，可能该运算符已被重载
                        ent.XData = new ResultBuffer(tmpList.ToArray());
                    }
                }
                catch(Exception ex) {
                    ed.WriteMessage($"\n处理图元时发生错误，ObjectId: {objId}, 错误信息: {ex.Message}");
                }
            }
        }

        [CommandMethod("XLF")]
        public static void XdataFilter()
        {
            ExecuteFilterCommand(
                "选择图元进行过滤",
                "选择 XData 参考图元",
                Core.FilterType.XdataFilter);
        }

        [CommandMethod("RXD")]
        public static void ReadXData()
        {
            using DBTrans trans = new();
            var ed = trans.Editor;
            var selResult = ed.GetSelection();
            if (selResult.Status != PromptStatus.OK) return;
            foreach (var objId in selResult.Value.GetObjectIds())
            {
                var ent = trans.GetObject<Entity>(objId, OpenMode.ForRead);
                if (ent.XData is null) continue;
                var xData = ent.GetXDataForApplication(nameof(GeneralFilterForACAD));
                if (xData is null) continue;
                var values = xData.AsArray().ToList();
                var dataStrings = values
                    .Where(tv => tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString)
                    .Select(tv => tv.Value.ToString())
                    .ToList();
                if (dataStrings.Count > 0)
                {
                    ed.WriteMessage($"\n图元 {objId.ToString()} 的跟踪数据：{string.Join(", ", dataStrings.ToArray())}");
                }
            }
        }

        [CommandMethod("XDD")]
        public static void XdataDelete()
        {
            using DBTrans trans = new();
            var ed = trans.Editor;

            PromptSelectionOptions targetPrompt = new PromptSelectionOptions
            {
                MessageForAdding = "选择要删除跟踪数据的图元",
            };

            SelectionFilter filter = new(new TypedValue[]{
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, nameof(GeneralFilterForACAD))
            });

            var selResult = ed.GetSelection(targetPrompt);
            if (selResult.Status != PromptStatus.OK) return;

            ed.WriteMessage($"\n输入要清除的跟踪数据名，输入all清除全部跟踪数据");
            var transString = ed.GetString("\n输入要删除的跟踪数据：");
            if (transString.Status != PromptStatus.OK) return;

            foreach (var objId in selResult.Value.GetObjectIds())
            {
                try
                {
                    var ent = trans.GetObject<Entity>(objId, OpenMode.ForWrite);
                    if (ent.XData is null) continue;
                    var xData = ent.GetXDataForApplication(nameof(GeneralFilterForACAD)).AsArray().ToList();
                    xData.RemoveAll(tv =>
                    {
                        if (transString.StringResult.Equals("all", StringComparison.OrdinalIgnoreCase) && tv.TypeCode != ((short)DxfCode.ExtendedDataRegAppName))
                        {
                            return true;
                        }
                        return tv.Value.ToString() == transString.StringResult;
                    });
                    ent.XData = new ResultBuffer(xData.ToArray());
                }
                catch { }
            }
        }
        
        [CommandMethod("test")]
        public static void test()
        {
            using DBTrans trans = new();
            trans.Editor.WriteMessage($"Test:{ nameof(GeneralFilterForACAD)}");
        }
    }
}