using System;
using System.Collections.Generic;
using System.Linq;
using ASMLite;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.PackageManager;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    public partial class ASMLiteWindow
    {
        // ── Install Path Tree UI ──────────────────────────────────────────────

        private MenuTreeNode GetCachedInstallPathTree()
        {
            // Invalidate cached tree when avatar changes.
            if (_lastInstallPathTreeAvatar != _selectedAvatar)
            {
                _cachedInstallPathTree = null;
                _lastInstallPathTreeAvatar = _selectedAvatar;
                _expandedInstallPaths.Clear();
            }

            if (_cachedInstallPathTree == null)
                _cachedInstallPathTree = BuildInstallPathTree(_selectedAvatar);

            return _cachedInstallPathTree;
        }

        private void DrawInstallPathTree(ASMLiteComponent component)
        {
            GetCachedInstallPathTree();

            string currentPath = component
                ? NormalizeOptionalString(component.customInstallPath)
                : NormalizeOptionalString(_pendingCustomInstallPath);

            EditorGUILayout.Space(2f);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Install Location", EditorStyles.miniBoldLabel);
            if (GUILayout.Button("↻", GUILayout.Width(22f), GUILayout.Height(14f)))
            {
                _cachedInstallPathTree = BuildInstallPathTree(_selectedAvatar);
                Repaint();
            }
            EditorGUILayout.EndHorizontal();

            if (_cachedInstallPathTree == null || _cachedInstallPathTree.Children.Count == 0)
            {
                EditorGUILayout.HelpBox("No expression menu paths were found on this avatar yet.", MessageType.None);
                return;
            }

            // Root row. Selects empty install path (menu root).
            bool rootSelected = string.IsNullOrEmpty(currentPath);
            var rootRect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            if (rootSelected && Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(rootRect, new Color(0.24f, 0.49f, 0.91f, 0.30f));
            if (GUI.Button(rootRect, rootSelected ? "(root)" : "(root)", rootSelected ? EditorStyles.boldLabel : EditorStyles.label))
            {
                ApplyInstallPathSelection(component, string.Empty);
                Repaint();
            }

            _installPathTreeScrollPos = EditorGUILayout.BeginScrollView(
                _installPathTreeScrollPos, GUILayout.Height(_installPathTreeHeight));

            foreach (var child in _cachedInstallPathTree.Children)
                DrawInstallPathTreeNode(child, component, currentPath, 0);

            EditorGUILayout.EndScrollView();

            // ── Resize handle ─────────────────────────────────────────────────
            // A narrow strip at the bottom-right that the user can drag up/down.
            var handleRect = EditorGUILayout.GetControlRect(false, 8f);
            handleRect = new Rect(handleRect.xMax - 24f, handleRect.y, 24f, 8f);

            EditorGUIUtility.AddCursorRect(handleRect, MouseCursor.ResizeVertical);

            if (Event.current.type == EventType.Repaint)
            {
                // Draw three small dots as a visual grip indicator.
                var dotColor = new Color(0.55f, 0.55f, 0.55f, 0.80f);
                float cx = handleRect.x + handleRect.width / 2f;
                float cy = handleRect.y + handleRect.height / 2f;
                for (int d = -1; d <= 1; d++)
                    EditorGUI.DrawRect(new Rect(cx + d * 5f - 1f, cy - 1f, 2f, 2f), dotColor);
            }

            if (Event.current.type == EventType.MouseDown && handleRect.Contains(Event.current.mousePosition))
            {
                _isDraggingTreeResize = true;
                Event.current.Use();
            }

            if (_isDraggingTreeResize)
            {
                if (Event.current.type == EventType.MouseDrag)
                {
                    _installPathTreeHeight = Mathf.Clamp(
                        _installPathTreeHeight + Event.current.delta.y, 80f, 600f);
                    Event.current.Use();
                    Repaint();
                }
                else if (Event.current.type == EventType.MouseUp)
                {
                    _isDraggingTreeResize = false;
                    Event.current.Use();
                }
            }
        }

        private void DrawInstallPathTreeNode(
            MenuTreeNode node,
            ASMLiteComponent component,
            string currentPath,
            int depth)
        {
            bool isSelected = string.Equals(currentPath, node.FullPath, StringComparison.Ordinal);
            bool hasChildren = node.Children.Count > 0;
            bool isExpanded = _expandedInstallPaths.Contains(node.FullPath);

            var rowRect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            float indentPx = depth * 14f + 2f;
            var activeRect = new Rect(rowRect.x + indentPx, rowRect.y, rowRect.width - indentPx, rowRect.height);

            // Selection highlight.
            if (isSelected && Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(activeRect, new Color(0.24f, 0.49f, 0.91f, 0.30f));

            // Foldout arrow. Toggles expand/collapse without selecting.
            if (hasChildren)
            {
                var arrowRect = new Rect(activeRect.x, activeRect.y, 14f, activeRect.height);
                bool toggled = EditorGUI.Foldout(arrowRect, isExpanded, GUIContent.none, true);
                if (toggled != isExpanded)
                {
                    if (toggled) _expandedInstallPaths.Add(node.FullPath);
                    else _expandedInstallPaths.Remove(node.FullPath);
                    isExpanded = toggled;
                    Repaint();
                }
            }

            // Label. Clicking selects this path as the install location.
            var labelRect = new Rect(
                activeRect.x + 14f, activeRect.y,
                activeRect.width - 14f, activeRect.height);

            if (GUI.Button(labelRect, node.Name, isSelected ? EditorStyles.boldLabel : EditorStyles.label))
            {
                ApplyInstallPathSelection(component, node.FullPath);
                Repaint();
            }

            if (hasChildren && isExpanded)
            {
                foreach (var child in node.Children)
                    DrawInstallPathTreeNode(child, component, currentPath, depth + 1);
            }
        }

        private static MenuTreeNode BuildInstallPathTree(VRCAvatarDescriptor avatar)
        {
            var root = new MenuTreeNode { Name = string.Empty, FullPath = string.Empty };
            if (avatar == null)
                return root;

            var allPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in GetAvatarSubmenuPaths(avatar)) allPaths.Add(p);
            foreach (var p in GetVrcFuryMenuPrefixes(avatar)) allPaths.Add(p);

            // Apply VRCFury MoveMenuItem remaps so install-path choices reflect
            // the effective post-move menu layout (destination paths) instead of
            // exposing stale pre-move source locations.
            var moveRemaps = GetVrcFuryMoveMenuPathRemaps(avatar);
            ApplyInstallPathMoveRemaps(allPaths, moveRemaps);

            var nodeMap = new Dictionary<string, MenuTreeNode>(StringComparer.Ordinal);
            nodeMap[string.Empty] = root;

            foreach (var path in allPaths.OrderBy(p => p, StringComparer.Ordinal))
                EnsureTreeNodeExists(nodeMap, path);

            SortTreeChildren(root);
            return root;
        }

        internal static string[] GetVisibleInstallPathOptionsForTesting(VRCAvatarDescriptor avatar)
        {
            var paths = new List<string>();
            CollectTreePaths(BuildInstallPathTree(avatar), paths);
            return paths
                .Where(path => !string.IsNullOrEmpty(path))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        internal static string[] GetVisibleParameterBackupOptionsForTesting(VRCAvatarDescriptor avatar)
        {
            return ASMLiteParameterBackupPresetResolver.SortVisibleNames(
                GetBackableParameterNames(avatar, PlanParameterBackupToggles(avatar),
                    avatar != null && avatar.GetComponentInChildren<ASMLiteComponent>(true) is ASMLiteComponent c && c.includeGoGoLocoEmoteParameters));
        }

        private static MenuTreeNode EnsureTreeNodeExists(
            Dictionary<string, MenuTreeNode> nodeMap, string path)
        {
            if (nodeMap.TryGetValue(path, out var existing))
                return existing;

            int slash = path.LastIndexOf('/');
            string parentPath = slash < 0 ? string.Empty : path.Substring(0, slash);
            string name = slash < 0 ? path : path.Substring(slash + 1);

            var parent = EnsureTreeNodeExists(nodeMap, parentPath);
            var node = new MenuTreeNode { Name = name, FullPath = path };
            parent.Children.Add(node);
            nodeMap[path] = node;
            return node;
        }

        private static void SortTreeChildren(MenuTreeNode node)
        {
            node.Children.Sort((a, b) =>
                string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            foreach (var child in node.Children)
                SortTreeChildren(child);
        }

        private static void CollectTreePaths(MenuTreeNode node, List<string> paths)
        {
            if (node == null || paths == null)
                return;

            if (!string.IsNullOrEmpty(node.FullPath))
                paths.Add(node.FullPath);

            for (int i = 0; i < node.Children.Count; i++)
                CollectTreePaths(node.Children[i], paths);
        }

        private static Dictionary<string, string> GetVrcFuryMoveMenuPathRemaps(VRCAvatarDescriptor avatar)
        {
            var remaps = new Dictionary<string, string>(StringComparer.Ordinal);
            if (avatar == null)
                return remaps;

            var behaviours = avatar.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
                    continue;

                var type = behaviour.GetType();
                if (type == null || !string.Equals(type.FullName, "VF.Model.VRCFury", StringComparison.Ordinal))
                    continue;

                var so = new SerializedObject(behaviour);
                var iterator = so.GetIterator();
                if (!iterator.NextVisible(true))
                    continue;

                var seenPaths = new HashSet<string>(StringComparer.Ordinal);
                do
                {
                    if (iterator.propertyType != SerializedPropertyType.ManagedReference)
                        continue;

                    string managedRefType = iterator.managedReferenceFullTypename;
                    if (string.IsNullOrWhiteSpace(managedRefType)
                        || managedRefType.IndexOf("MoveMenuItem", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    string managedPath = iterator.propertyPath;
                    if (!seenPaths.Add(managedPath))
                        continue;

                    var fromProp = so.FindProperty(managedPath + ".fromPath");
                    var toProp = so.FindProperty(managedPath + ".toPath");
                    if (fromProp == null || toProp == null)
                        continue;
                    if (fromProp.propertyType != SerializedPropertyType.String
                        || toProp.propertyType != SerializedPropertyType.String)
                        continue;

                    string fromPath = NormalizeSlashPath(fromProp.stringValue);
                    string toPath = NormalizeSlashPath(toProp.stringValue);
                    if (string.IsNullOrWhiteSpace(toPath))
                        continue;

                    if (!remaps.ContainsKey(fromPath ?? string.Empty))
                        remaps[fromPath ?? string.Empty] = toPath;
                } while (iterator.NextVisible(true));
            }

            return remaps;
        }

        private static void ApplyInstallPathMoveRemaps(HashSet<string> allPaths, Dictionary<string, string> remaps)
        {
            if (allPaths == null || remaps == null || remaps.Count == 0)
                return;

            foreach (var kv in remaps)
            {
                string fromPath = kv.Key ?? string.Empty;
                string toPath = kv.Value ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(fromPath))
                {
                    allPaths.RemoveWhere(path =>
                        string.Equals(path, fromPath, StringComparison.Ordinal)
                        || path.StartsWith(fromPath + "/", StringComparison.Ordinal));
                }

                AddPathAndParents(allPaths, toPath);
            }
        }

        private static void AddPathAndParents(HashSet<string> allPaths, string fullPath)
        {
            if (allPaths == null || string.IsNullOrWhiteSpace(fullPath))
                return;

            string normalized = NormalizeSlashPath(fullPath);
            if (string.IsNullOrWhiteSpace(normalized))
                return;

            string[] segments = normalized.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return;

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < segments.Length; i++)
            {
                if (sb.Length > 0)
                    sb.Append('/');
                sb.Append(segments[i]);
                allPaths.Add(sb.ToString());
            }
        }

        private static string[] GetAvatarSubmenuPaths(VRCAvatarDescriptor avatar)
        {
            if (avatar == null || avatar.expressionsMenu == null)
                return Array.Empty<string>();

            var allPaths = new HashSet<string>(StringComparer.Ordinal);
            var parentPaths = new HashSet<string>(StringComparer.Ordinal);
            var visitedMenus = new HashSet<VRCExpressionsMenu>();
            CollectSubmenuPathsRecursive(avatar.expressionsMenu, string.Empty, allPaths, parentPaths, visitedMenus);

            // Return every submenu path. Parent folders are valid install locations too.
            return allPaths
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
        }

        private static bool IsAsmLiteGeneratedPresetsMenu(VRCExpressionsMenu menu)
        {
            return ASMLiteWindowOperations.IsGeneratedPresetsMenu(menu);
        }

        private static bool IsAsmLiteGeneratedMenuAsset(VRCExpressionsMenu menu)
        {
            return ASMLiteWindowOperations.IsGeneratedMenuAsset(menu);
        }

        private static string[] GetVrcFuryMenuPrefixes(VRCAvatarDescriptor avatar)
        {
            if (avatar == null)
                return Array.Empty<string>();

            var paths = new HashSet<string>(StringComparer.Ordinal);
            var behaviours = avatar.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
                    continue;

                var type = behaviour.GetType();
                if (type == null || !string.Equals(type.FullName, "VF.Model.VRCFury", StringComparison.Ordinal))
                    continue;

                var so = new SerializedObject(behaviour);
                so.Update();

                // FullController: content.menus array with prefix + menu asset pairs.
                var menusProperty = so.FindProperty("content.menus");
                if (menusProperty != null && menusProperty.isArray)
                {
                    for (int menuIndex = 0; menuIndex < menusProperty.arraySize; menuIndex++)
                    {
                        var menuEntry = menusProperty.GetArrayElementAtIndex(menuIndex);
                        if (menuEntry == null)
                            continue;

                        var prefixProperty = menuEntry.FindPropertyRelative("prefix");
                        string normalizedPrefix = prefixProperty == null
                            ? string.Empty
                            : NormalizeMenuPathSegment(prefixProperty.stringValue);

                        if (!string.IsNullOrEmpty(normalizedPrefix))
                            paths.Add(normalizedPrefix);

                        var menuObjRef = FindVrcFuryMenuObjectReference(menuEntry);
                        var menuAsset = menuObjRef != null ? menuObjRef.objectReferenceValue as VRCExpressionsMenu : null;
                        if (menuAsset != null)
                        {
                            var visitedMenus = new HashSet<VRCExpressionsMenu>();
                            CollectVrcFuryMenuPathsRecursive(menuAsset, normalizedPrefix, paths, visitedMenus);
                        }
                    }
                }

                // Toggle / SPS / other features: iterate ALL string properties under
                // "content" whose name starts with "menu". This is robust across VRCFury
                // versions without hardcoding per-type field names like "menuPath".
                ScanVrcFuryContentForMenuPaths(so, paths);
            }

            return paths
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>
        /// Iterates all serialized string properties under a VRCFury component's "content"
        /// managed reference and collects parent path segments from any property whose name
        /// starts with "menu". Works across VRCFury versions (Toggle, SPS, etc.) without
        /// hardcoding per-type field names.
        /// </summary>
        private static void ScanVrcFuryContentForMenuPaths(SerializedObject so, HashSet<string> paths)
        {
            var contentProp = so.FindProperty("content");
            if (contentProp == null)
                return;

            var it = contentProp.Copy();

            // Enter the managed reference's first child property.
            if (!it.Next(true))
                return;

            int baseDepth = contentProp.depth;

            while (it.depth > baseDepth)
            {
                if (it.propertyType == SerializedPropertyType.String)
                {
                    string val = it.stringValue;
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        string lowerName = it.name.ToLowerInvariant();

                        // Match fields whose name starts with "menu" (e.g. FullController
                        // menuPath variants), OR known path/name carriers used by VRCFury
                        // features:
                        //   - name with slash (Toggle-style menu/item path)
                        //   - *Path fields (e.g. MoveMenuItem.toPath, legacy content.path)
                        bool isMenuField = lowerName.StartsWith("menu", StringComparison.Ordinal);
                        bool isNamePath = lowerName == "name" && val.IndexOf('/') >= 0;
                        bool isPathField = lowerName.EndsWith("path", StringComparison.Ordinal) && val.IndexOf('/') >= 0;

                        if (isMenuField || isNamePath || isPathField)
                        {
                            string[] segs = val.Split('/');
                            // For Toggle "name" fields the last segment is the item name, not a
                            // folder. Stop one short so only real parent menus are offered.
                            // For menu/path destination fields (menuPath, toPath, path), include
                            // all segments because the full value is itself a folder path.
                            int segLimit = isNamePath ? segs.Length - 1 : segs.Length;
                            var sb = new System.Text.StringBuilder();
                            for (int si = 0; si < segLimit; si++)
                            {
                                string seg = NormalizeMenuPathSegment(segs[si]);
                                if (string.IsNullOrEmpty(seg)) continue;
                                if (sb.Length > 0) sb.Append('/');
                                sb.Append(seg);
                                paths.Add(sb.ToString());
                            }
                        }
                    }
                }

                // Enter children up to 4 levels deep inside content; skip deeper subtrees.
                if (!it.Next(it.depth < baseDepth + 4))
                    break;
            }
        }

        private static SerializedProperty FindVrcFuryMenuObjectReference(SerializedProperty menuEntry)
        {
            if (menuEntry == null)
                return null;

            // Most common FullController schema path.
            var direct = menuEntry.FindPropertyRelative("menu.objRef");
            if (direct != null)
                return direct;

            // Fallback for nested serialized layouts.
            var menuProperty = menuEntry.FindPropertyRelative("menu");
            if (menuProperty == null)
                return null;

            return menuProperty.FindPropertyRelative("objRef");
        }

        private static void CollectVrcFuryMenuPathsRecursive(
            VRCExpressionsMenu menu,
            string parentPath,
            HashSet<string> paths,
            HashSet<VRCExpressionsMenu> visitedMenus)
        {
            if (menu == null || !visitedMenus.Add(menu) || menu.controls == null)
                return;

            for (int i = 0; i < menu.controls.Count; i++)
            {
                var control = menu.controls[i];
                if (control == null || control.type != VRCExpressionsMenu.Control.ControlType.SubMenu || control.subMenu == null)
                    continue;

                if (IsAsmLiteGeneratedMenuAsset(control.subMenu))
                    continue;

                string segment = NormalizeMenuPathSegment(control.name);
                string fullPath = string.IsNullOrEmpty(parentPath)
                    ? segment
                    : (string.IsNullOrEmpty(segment) ? parentPath : $"{parentPath}/{segment}");

                if (!string.IsNullOrEmpty(fullPath))
                    paths.Add(fullPath);

                CollectVrcFuryMenuPathsRecursive(control.subMenu, fullPath, paths, visitedMenus);
            }
        }

        private static void CollectSubmenuPathsRecursive(
            VRCExpressionsMenu menu,
            string parentPath,
            HashSet<string> allPaths,
            HashSet<string> parentPaths,
            HashSet<VRCExpressionsMenu> visitedMenus)
        {
            if (menu == null || !visitedMenus.Add(menu) || menu.controls == null)
                return;

            for (int i = 0; i < menu.controls.Count; i++)
            {
                var control = menu.controls[i];
                if (control == null || control.type != VRCExpressionsMenu.Control.ControlType.SubMenu || control.subMenu == null)
                    continue;

                if (IsAsmLiteGeneratedPresetsMenu(control.subMenu))
                    continue;

                string segment = NormalizeMenuPathSegment(control.name);
                string fullPath = string.IsNullOrEmpty(parentPath)
                    ? segment
                    : (string.IsNullOrEmpty(segment) ? parentPath : $"{parentPath}/{segment}");

                if (string.IsNullOrEmpty(fullPath))
                    continue;

                allPaths.Add(fullPath);
                if (HasSubmenuChildren(control.subMenu))
                    parentPaths.Add(fullPath);

                CollectSubmenuPathsRecursive(control.subMenu, fullPath, allPaths, parentPaths, visitedMenus);
            }
        }

        private static bool HasSubmenuChildren(VRCExpressionsMenu menu)
        {
            if (menu == null || menu.controls == null)
                return false;

            for (int i = 0; i < menu.controls.Count; i++)
            {
                var control = menu.controls[i];
                if (control != null && control.type == VRCExpressionsMenu.Control.ControlType.SubMenu && control.subMenu != null)
                    return true;
            }

            return false;
        }

        private static string NormalizeMenuPathSegment(string value)
        {
            string normalized = NormalizeOptionalString(value)
                .Replace('\\', '/')
                .Trim('/');

            return normalized;
        }
    }
}
