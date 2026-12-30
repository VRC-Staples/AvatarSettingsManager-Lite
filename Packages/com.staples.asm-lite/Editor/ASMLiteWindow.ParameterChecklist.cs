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
        // ── Parameter Backup Tree UI ──────────────────────────────────────────

        private static Dictionary<string, string> BuildHiddenAssignedByVisibleOriginalMap(IReadOnlyCollection<string> visibleParamNames)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (visibleParamNames == null || visibleParamNames.Count == 0)
                return map;

            var visibleSet = new HashSet<string>(visibleParamNames, StringComparer.Ordinal);
            var mappings = ASMLiteToggleNameBroker.GetLatestGlobalParamMappings();
            if (mappings == null || mappings.Length == 0)
                return map;

            for (int i = 0; i < mappings.Length; i++)
            {
                var mapping = mappings[i];
                if (string.IsNullOrWhiteSpace(mapping.OriginalGlobalParam)
                    || string.IsNullOrWhiteSpace(mapping.AssignedGlobalParam))
                    continue;

                if (!visibleSet.Contains(mapping.OriginalGlobalParam))
                    continue;
                if (visibleSet.Contains(mapping.AssignedGlobalParam))
                    continue;

                if (!map.ContainsKey(mapping.OriginalGlobalParam))
                    map.Add(mapping.OriginalGlobalParam, mapping.AssignedGlobalParam);
            }

            return map;
        }

        private static HashSet<string> NormalizeExcludedSetForVisibleRows(
            IEnumerable<string> excludedRaw,
            Dictionary<string, string> hiddenAssignedByVisibleOriginal)
        {
            var normalized = new HashSet<string>(StringComparer.Ordinal);
            if (excludedRaw != null)
            {
                foreach (var name in excludedRaw)
                {
                    if (!string.IsNullOrWhiteSpace(name))
                        normalized.Add(name);
                }
            }

            if (hiddenAssignedByVisibleOriginal != null)
            {
                foreach (var kv in hiddenAssignedByVisibleOriginal)
                {
                    string original = kv.Key;
                    string assigned = kv.Value;
                    if (normalized.Contains(assigned))
                        normalized.Add(original);
                }
            }

            return normalized;
        }

        private static string[] ExpandExcludedForStorage(
            HashSet<string> visibleExcluded,
            Dictionary<string, string> hiddenAssignedByVisibleOriginal)
        {
            var expanded = new HashSet<string>(visibleExcluded ?? new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);

            if (hiddenAssignedByVisibleOriginal != null)
            {
                foreach (var kv in hiddenAssignedByVisibleOriginal)
                {
                    if (expanded.Contains(kv.Key))
                        expanded.Add(kv.Value);
                }
            }

            return expanded.OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        private bool IncludeEmotes(ASMLiteComponent component) =>
            component ? component.includeGoGoLocoEmoteParameters : _customizationDraft.IncludeGoGoLocoEmoteParameters;

        private void EnsureCachedParameterDiscovery()
        {
            if (_lastParamListAvatar != _selectedAvatar)
            {
                _cachedParamList = null;
                _cachedParamTree = null;
                _expandedParamMenuPaths.Clear();
                _lastParamListAvatar = _selectedAvatar;
            }
            if (_cachedParamList == null || _cachedParamTree == null || _cachedIncludeEmotes != IncludeEmotes(GetOrRefreshComponent()))
                RefreshParameterDiscovery();
        }

        private void RefreshParameterDiscovery()
        {
            var plannedToggles = PlanParameterBackupToggles(_selectedAvatar);
            _cachedIncludeEmotes = IncludeEmotes(GetOrRefreshComponent());
            _cachedParamList = GetBackableParameterNames(_selectedAvatar, plannedToggles, _cachedIncludeEmotes);
            _cachedParamTree = BuildParamTree(_selectedAvatar, _cachedParamList, plannedToggles);
        }

        private static (ASMLiteToggleNameBroker.ToggleCandidate Candidate, string Name)[] PlanParameterBackupToggles(
            VRCAvatarDescriptor avatar)
        {
            if (avatar == null)
                return Array.Empty<(ASMLiteToggleNameBroker.ToggleCandidate, string)>();

            var candidates = ASMLiteToggleNameBroker.DiscoverEligibleToggleCandidates(avatar.gameObject, requireAsmLiteScope: false);
            return ASMLiteToggleNameBroker.PlanDeterministicGlobalNames(candidates, avatar, out _, out _, out _);
        }

        private void DrawParameterChecklist(ASMLiteComponent component)
        {
            EnsureCachedParameterDiscovery();

            EditorGUILayout.Space(2f);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Parameter Backup", EditorStyles.miniBoldLabel);
            if (GUILayout.Button("↻", GUILayout.Width(22f), GUILayout.Height(14f)))
            {
                RefreshParameterDiscovery();
                Repaint();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField("Uncheck parameters to exclude them from backup.", EditorStyles.wordWrappedMiniLabel);

            if (_cachedParamList == null || _cachedParamList.Length == 0)
            {
                EditorGUILayout.HelpBox("No expression parameters were found on this avatar yet.", MessageType.None);
                return;
            }

            // Build hidden mapping: visible original param -> hidden assigned ASM_VF_* alias.
            var hiddenAssignedByVisibleOriginal = BuildHiddenAssignedByVisibleOriginalMap(_cachedParamList);

            // Match checklist rows by the exact parameter key, not the display label.
            string[] currentExcluded = component ? component.excludedParameterNames : _pendingExcludedParameterNames;
            var excludedSet = NormalizeExcludedSetForVisibleRows(currentExcluded, hiddenAssignedByVisibleOriginal);
            var originalExcluded = new HashSet<string>(excludedSet, StringComparer.Ordinal);

            _paramChecklistScrollPos = EditorGUILayout.BeginScrollView(
                _paramChecklistScrollPos, GUILayout.Height(_paramChecklistHeight));

            foreach (var child in _cachedParamTree.Children)
                DrawParamTreeNode(child, excludedSet, 0);

            EditorGUILayout.EndScrollView();

            // Write back if anything changed.
            if (!excludedSet.SetEquals(originalExcluded))
            {
                string[] newExcluded = ExpandExcludedForStorage(excludedSet, hiddenAssignedByVisibleOriginal);
                if (component)
                {
                    Undo.RecordObject(component, "Change ASM-Lite Parameter Backup");
                    component.excludedParameterNames = newExcluded;
                    EditorUtility.SetDirty(component);
                }
                else
                {
                    _pendingExcludedParameterNames = newExcluded;
                }
                Repaint();
            }

            // ── Resize handle ─────────────────────────────────────────────────
            var handleRect = EditorGUILayout.GetControlRect(false, 8f);
            handleRect = new Rect(handleRect.xMax - 24f, handleRect.y, 24f, 8f);
            EditorGUIUtility.AddCursorRect(handleRect, MouseCursor.ResizeVertical);

            if (Event.current.type == EventType.Repaint)
            {
                var dotColor = new Color(0.55f, 0.55f, 0.55f, 0.80f);
                float cx = handleRect.x + handleRect.width / 2f;
                float cy = handleRect.y + handleRect.height / 2f;
                for (int d = -1; d <= 1; d++)
                    EditorGUI.DrawRect(new Rect(cx + d * 5f - 1f, cy - 1f, 2f, 2f), dotColor);
            }

            if (Event.current.type == EventType.MouseDown && handleRect.Contains(Event.current.mousePosition))
            {
                _isDraggingParamResize = true;
                Event.current.Use();
            }

            if (_isDraggingParamResize)
            {
                if (Event.current.type == EventType.MouseDrag)
                {
                    _paramChecklistHeight = Mathf.Clamp(
                        _paramChecklistHeight + Event.current.delta.y, 60f, 400f);
                    Event.current.Use();
                    Repaint();
                }
                else if (Event.current.type == EventType.MouseUp)
                {
                    _isDraggingParamResize = false;
                    Event.current.Use();
                }
            }
        }

        private void DrawParamTreeNode(ParamTreeNode node, HashSet<string> excludedSet, int depth)
        {
            float indentPx = depth * 14f + 2f;

            if (node.IsParam)
            {
                // Checkbox row for a parameter leaf.
                // Add extra offset so child-item checkboxes sit to the right of
                // category checkboxes/foldouts and read as subordinate rows.
                const float childItemOffset = 12f;
                var rowRect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                var labelRect = new Rect(rowRect.x + indentPx + childItemOffset, rowRect.y, rowRect.width - indentPx - childItemOffset, rowRect.height);
                bool isIncluded = !excludedSet.Contains(node.ParamName);
                bool newIncluded = EditorGUI.ToggleLeft(labelRect, node.Name, isIncluded);
                if (newIncluded != isIncluded)
                {
                    if (newIncluded) excludedSet.Remove(node.ParamName);
                    else             excludedSet.Add(node.ParamName);
                }
            }
            else
            {
                // Folder row. Foldout arrow + category checkbox + label.
                bool isExpanded = _expandedParamMenuPaths.Contains(node.MenuPath);
                var rowRect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                var activeRect = new Rect(rowRect.x + indentPx, rowRect.y, rowRect.width - indentPx, rowRect.height);

                var arrowRect = new Rect(activeRect.x, activeRect.y, 14f, activeRect.height);
                bool toggled = EditorGUI.Foldout(arrowRect, isExpanded, GUIContent.none, true);
                if (toggled != isExpanded)
                {
                    if (toggled) _expandedParamMenuPaths.Add(node.MenuPath);
                    else         _expandedParamMenuPaths.Remove(node.MenuPath);
                    Repaint();
                }

                int totalLeafCount = CountParamLeafNodes(node);
                int includedLeafCount = CountIncludedParamLeafNodes(node, excludedSet);
                bool allIncluded = totalLeafCount > 0 && includedLeafCount == totalLeafCount;
                bool mixed = includedLeafCount > 0 && includedLeafCount < totalLeafCount;

                var toggleRect = new Rect(activeRect.x + 14f, activeRect.y, 16f, activeRect.height);
                EditorGUI.showMixedValue = mixed;
                bool newAllIncluded = EditorGUI.Toggle(toggleRect, allIncluded);
                EditorGUI.showMixedValue = false;

                if (newAllIncluded != allIncluded || (mixed && Event.current.type == EventType.MouseUp && toggleRect.Contains(Event.current.mousePosition)))
                {
                    SetFolderIncludedState(node, excludedSet, newAllIncluded);
                }

                var labelRect = new Rect(activeRect.x + 32f, activeRect.y, activeRect.width - 32f, activeRect.height);
                EditorGUI.LabelField(labelRect, node.Name, EditorStyles.boldLabel);

                if (toggled)
                    foreach (var child in node.Children)
                        DrawParamTreeNode(child, excludedSet, depth + 1);
            }
        }

        private static int CountParamLeafNodes(ParamTreeNode node)
        {
            if (node == null)
                return 0;
            if (node.IsParam)
                return 1;

            int count = 0;
            for (int i = 0; i < node.Children.Count; i++)
                count += CountParamLeafNodes(node.Children[i]);
            return count;
        }

        private static int CountIncludedParamLeafNodes(ParamTreeNode node, HashSet<string> excludedSet)
        {
            if (node == null)
                return 0;

            if (node.IsParam)
                return excludedSet.Contains(node.ParamName) ? 0 : 1;

            int count = 0;
            for (int i = 0; i < node.Children.Count; i++)
                count += CountIncludedParamLeafNodes(node.Children[i], excludedSet);
            return count;
        }

        private static void SetFolderIncludedState(ParamTreeNode node, HashSet<string> excludedSet, bool include)
        {
            if (node == null)
                return;

            if (node.IsParam)
            {
                if (include) excludedSet.Remove(node.ParamName);
                else         excludedSet.Add(node.ParamName);
                return;
            }

            for (int i = 0; i < node.Children.Count; i++)
                SetFolderIncludedState(node.Children[i], excludedSet, include);
        }

        private static ParamTreeNode BuildParamTree(
            VRCAvatarDescriptor avatar,
            string[] backableParams,
            (ASMLiteToggleNameBroker.ToggleCandidate Candidate, string Name)[] plannedToggles)
        {
            var root = new ParamTreeNode { Name = string.Empty, MenuPath = string.Empty };
            if (avatar == null || backableParams.Length == 0) return root;

            // Build VRCFury Toggle metadata so ASM_VF_* global parameters can be
            // grouped under their real menu paths with friendly labels instead of
            // falling into the "(No menu)" bucket with raw global names.
            var vrcFuryMeta = BuildVrcFuryGlobalParamMetadata(avatar, plannedToggles);

            // Reuse the same VRCFury menu-prefix discovery strategy as the custom
            // install-path tree, then map each normalized prefix token so ASM_VF_*
            // deterministic names can be mapped back to real menu folders.
            var sanitizedPrefixToMenuPath = new Dictionary<string, string>(StringComparer.Ordinal);
            var vrcFuryMenuPrefixes = GetVrcFuryMenuPrefixes(avatar);
            for (int i = 0; i < vrcFuryMenuPrefixes.Length; i++)
            {
                string menuPrefix = vrcFuryMenuPrefixes[i];
                if (string.IsNullOrWhiteSpace(menuPrefix))
                    continue;

                string token = ASMLiteToggleNameBroker.SanitizePathToken(menuPrefix);
                if (string.IsNullOrWhiteSpace(token))
                    continue;

                if (!sanitizedPrefixToMenuPath.ContainsKey(token))
                    sanitizedPrefixToMenuPath[token] = menuPrefix;
            }

            // Map each param name → the menu folder path where it appears.
            var paramToMenuPath = new Dictionary<string, string>(StringComparer.Ordinal);
            if (avatar.expressionsMenu != null)
                ScanMenuForParamLocations(avatar.expressionsMenu, string.Empty, paramToMenuPath,
                    new HashSet<VRCExpressionsMenu>());

            // Augment with VRCFury-assigned global parameters (ASM_VF_*) when a menu
            // path hint is available. This keeps Toggle-generated parameters out of
            // the "(No menu)" catch-all when they are actually driven from a menu.
            foreach (var kvp in vrcFuryMeta)
            {
                string paramName = kvp.Key;
                var meta = kvp.Value;
                if (string.IsNullOrEmpty(meta.MenuPath))
                    continue;
                if (!paramToMenuPath.ContainsKey(paramName))
                    paramToMenuPath[paramName] = meta.MenuPath;
            }

            // Build folder nodes mirroring the menu hierarchy.
            var menuNodes = new Dictionary<string, ParamTreeNode>(StringComparer.Ordinal);
            menuNodes[string.Empty] = root;

            var unassigned = new List<string>();
            var assigned = new List<(string MenuPath, string DisplayName, string ParamName)>();
            foreach (var paramName in backableParams)
            {
                string menuPath = null;
                if (paramToMenuPath.TryGetValue(paramName, out string mappedPath) && mappedPath != null)
                    menuPath = mappedPath;

                string displayName = paramName;
                if (vrcFuryMeta.TryGetValue(paramName, out var meta) && !string.IsNullOrEmpty(meta.DisplayName))
                    displayName = meta.DisplayName;

                // Decode generated names only if the toggle plan didn't supply a known label.
                if (displayName == paramName
                    && paramName.StartsWith(ASMLiteToggleNameBroker.GlobalPrefix, StringComparison.Ordinal)
                    && TryInferMenuPathAndDisplayNameFromAsmVfGlobalName(
                        paramName,
                        sanitizedPrefixToMenuPath,
                        out string inferredAsmMenuPath,
                        out string inferredAsmDisplayName))
                {
                    menuPath = inferredAsmMenuPath;
                    displayName = inferredAsmDisplayName;
                }

                // Fallback: when a parameter name itself encodes a menu-like path
                // (common in some VRCFury Toggle outputs), infer folder + label
                // directly from that path so it does not land in "(No menu)".
                if (string.IsNullOrEmpty(menuPath)
                    && TryInferMenuPathAndDisplayNameFromParamName(paramName, out string inferredMenuPath, out string inferredDisplayName))
                {
                    menuPath = inferredMenuPath;
                    if (string.IsNullOrEmpty(displayName) || string.Equals(displayName, paramName, StringComparison.Ordinal))
                        displayName = inferredDisplayName;
                }

                if (string.IsNullOrEmpty(menuPath))
                {
                    unassigned.Add(paramName);
                    continue;
                }

                assigned.Add((menuPath, string.IsNullOrWhiteSpace(displayName) ? paramName : displayName, paramName));
            }

            // Suffix duplicate display names within the same menu folder so they are
            // distinguishable (Rezz1, Rezz2, ...).
            var totalByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < assigned.Count; i++)
            {
                var entry = assigned[i];
                string key = entry.MenuPath + "\u001F" + entry.DisplayName;
                totalByKey[key] = totalByKey.TryGetValue(key, out int count) ? count + 1 : 1;
            }

            var nextIndexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < assigned.Count; i++)
            {
                var entry = assigned[i];
                string key = entry.MenuPath + "\u001F" + entry.DisplayName;

                string finalDisplayName = entry.DisplayName;
                if (totalByKey.TryGetValue(key, out int total) && total > 1)
                {
                    int idx = nextIndexByKey.TryGetValue(key, out int next) ? next : 1;
                    nextIndexByKey[key] = idx + 1;
                    finalDisplayName = entry.DisplayName + idx;
                }

                var folderNode = EnsureParamMenuNode(menuNodes, entry.MenuPath);
                folderNode.Children.Add(new ParamTreeNode { Name = finalDisplayName, ParamName = entry.ParamName });
            }

            // Unassigned params shown in a catch-all group.
            if (unassigned.Count > 0)
            {
                const string unassignedPath = "\x01unassigned";
                var group = new ParamTreeNode { Name = "(No menu)", MenuPath = unassignedPath };
                foreach (var p in unassigned)
                {
                    string displayName = p;
                    if (vrcFuryMeta.TryGetValue(p, out var meta) && !string.IsNullOrEmpty(meta.DisplayName))
                        displayName = meta.DisplayName;

                    group.Children.Add(new ParamTreeNode { Name = displayName, ParamName = p });
                }
                root.Children.Add(group);
            }

            SortParamTreeChildren(root);
            return root;
        }

        /// <summary>
        /// Builds a map from VRCFury toggle-like managed-reference payloads to
        /// parameter metadata (menu path + friendly display name).
        ///
        /// This intentionally does not hard-require a specific managed-reference type
        /// name so it remains compatible across VRCFury schema variants.
        /// </summary>
        private static Dictionary<string, (string MenuPath, string DisplayName)> BuildVrcFuryGlobalParamMetadata(
            VRCAvatarDescriptor avatar,
            (ASMLiteToggleNameBroker.ToggleCandidate Candidate, string Name)[] plannedToggles)
        {
            var result = new Dictionary<string, (string MenuPath, string DisplayName)>(StringComparer.Ordinal);

            var behaviours = avatar.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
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

                    string togglePropertyPath = iterator.propertyPath;
                    if (!seenPaths.Add(togglePropertyPath))
                        continue;

                    var useGlobalProp = so.FindProperty(togglePropertyPath + ".useGlobalParam");
                    var globalParamProp = so.FindProperty(togglePropertyPath + ".globalParam");
                    var menuPathProp = so.FindProperty(togglePropertyPath + ".menuPath");
                    var nameProp = so.FindProperty(togglePropertyPath + ".name");
                    var labelProp = so.FindProperty(togglePropertyPath + ".label");
                    var paramNameProp = so.FindProperty(togglePropertyPath + ".paramName");

                    bool hasAnyToggleFields = useGlobalProp != null
                        || globalParamProp != null
                        || menuPathProp != null
                        || nameProp != null
                        || labelProp != null
                        || paramNameProp != null;

                    if (!hasAnyToggleFields)
                        continue;

                    bool useGlobal = useGlobalProp != null
                        && useGlobalProp.propertyType == SerializedPropertyType.Boolean
                        && useGlobalProp.boolValue;

                    string globalName = globalParamProp != null && globalParamProp.propertyType == SerializedPropertyType.String
                        ? (globalParamProp.stringValue ?? string.Empty).Trim()
                        : string.Empty;

                    string rawMenuPath = menuPathProp != null && menuPathProp.propertyType == SerializedPropertyType.String
                        ? menuPathProp.stringValue ?? string.Empty
                        : string.Empty;

                    string rawName = nameProp != null && nameProp.propertyType == SerializedPropertyType.String
                        ? nameProp.stringValue ?? string.Empty
                        : string.Empty;

                    string rawLabel = labelProp != null && labelProp.propertyType == SerializedPropertyType.String
                        ? labelProp.stringValue ?? string.Empty
                        : string.Empty;

                    string rawParamName = paramNameProp != null && paramNameProp.propertyType == SerializedPropertyType.String
                        ? paramNameProp.stringValue ?? string.Empty
                        : string.Empty;

                    string rawNamePath = !string.IsNullOrWhiteSpace(rawName) && rawName.IndexOf('/') >= 0
                        ? rawName
                        : string.Empty;

                    string resolvedPathSource = !string.IsNullOrWhiteSpace(rawMenuPath)
                        ? rawMenuPath
                        : rawNamePath;

                    string normalizedFullPath = NormalizeSlashPath(resolvedPathSource);
                    string normalizedMenuPath = normalizedFullPath;
                    string displayName = string.Empty;

                    if (!string.IsNullOrWhiteSpace(rawLabel))
                    {
                        displayName = rawLabel.Trim();
                    }
                    else if (!string.IsNullOrWhiteSpace(rawNamePath))
                    {
                        string[] nameParts = NormalizeSlashPath(rawNamePath).Split('/');
                        if (nameParts.Length > 0)
                        {
                            displayName = nameParts[nameParts.Length - 1];
                            if (nameParts.Length > 1)
                                normalizedMenuPath = string.Join("/", nameParts.Take(nameParts.Length - 1));
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(rawName))
                    {
                        displayName = rawName.Trim();
                    }
                    else if (!string.IsNullOrWhiteSpace(rawParamName))
                    {
                        displayName = rawParamName.Trim();
                    }

                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        if (!string.IsNullOrWhiteSpace(normalizedFullPath))
                        {
                            int lastSlash = normalizedFullPath.LastIndexOf('/');
                            if (lastSlash >= 0 && lastSlash < normalizedFullPath.Length - 1)
                            {
                                displayName = normalizedFullPath.Substring(lastSlash + 1);
                                normalizedMenuPath = normalizedFullPath.Substring(0, lastSlash);
                            }
                            else
                            {
                                displayName = normalizedFullPath;
                            }
                        }
                    }

                    // Candidate parameter names this toggle payload may emit.
                    var candidateParamNames = new List<string>(3);
                    if (useGlobal && !string.IsNullOrWhiteSpace(globalName))
                        candidateParamNames.Add(globalName);
                    if (!string.IsNullOrWhiteSpace(rawParamName))
                        candidateParamNames.Add(rawParamName.Trim());
                    if (!string.IsNullOrWhiteSpace(rawName) && rawName.IndexOf('/') < 0)
                        candidateParamNames.Add(rawName.Trim());

                    for (int c = 0; c < candidateParamNames.Count; c++)
                    {
                        string candidate = candidateParamNames[c];
                        if (string.IsNullOrWhiteSpace(candidate))
                            continue;
                        if (result.ContainsKey(candidate))
                            continue;

                        string resolvedDisplay = string.IsNullOrWhiteSpace(displayName) ? candidate : displayName;
                        if (candidate.StartsWith(ASMLiteToggleNameBroker.GlobalPrefix, StringComparison.Ordinal))
                            resolvedDisplay = candidate;

                        result[candidate] = (normalizedMenuPath, resolvedDisplay);
                    }
                } while (iterator.NextVisible(true));
            }

            // Also include deterministic names for eligible toggle candidates that
            // are not currently materialized into avatar expression parameters.
            foreach (var (candidate, name) in plannedToggles)
            {
                string fullPath = NormalizeSlashPath(candidate.MenuPathHint);
                if (fullPath.IndexOf('/') >= 0 && TrySplitMenuPathForLabel(fullPath, out string folder, out string label))
                    result[name] = (folder, label);
                else
                    result[name] = (fullPath, name);
            }

            return result;
        }

        private static string NormalizeSlashPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string normalized = value.Replace('\\', '/');
            var rawSegments = normalized.Split('/');
            var cleanSegments = new List<string>(rawSegments.Length);
            for (int i = 0; i < rawSegments.Length; i++)
            {
                string segment = NormalizeMenuPathSegment(rawSegments[i]);
                if (!string.IsNullOrEmpty(segment))
                    cleanSegments.Add(segment);
            }

            return cleanSegments.Count == 0 ? string.Empty : string.Join("/", cleanSegments);
        }

        private static bool TryInferMenuPathAndDisplayNameFromAsmVfGlobalName(
            string paramName,
            Dictionary<string, string> sanitizedPrefixToMenuPath,
            out string menuPath,
            out string displayName)
        {
            menuPath = string.Empty;
            displayName = string.Empty;

            if (string.IsNullOrWhiteSpace(paramName))
                return false;
            if (!paramName.StartsWith(ASMLiteToggleNameBroker.GlobalPrefix, StringComparison.Ordinal))
                return false;

            string withoutPrefix = paramName.Substring(ASMLiteToggleNameBroker.GlobalPrefix.Length);
            int split = withoutPrefix.IndexOf("__", StringComparison.Ordinal);
            if (split <= 0)
                return false;

            string menuToken = withoutPrefix.Substring(0, split);

            // First try exact token->path match from discovered VRCFury menu prefixes.
            if (sanitizedPrefixToMenuPath != null
                && sanitizedPrefixToMenuPath.TryGetValue(menuToken, out string exactPath)
                && !string.IsNullOrWhiteSpace(exactPath))
            {
                string normalized = NormalizeSlashPath(exactPath);
                if (TrySplitMenuPathForLabel(normalized, out menuPath, out displayName))
                    return true;
            }

            // Then try longest discovered prefix token match. This handles deterministic
            // names where menuToken includes the leaf label (e.g. prefix + _Bass).
            if (sanitizedPrefixToMenuPath != null && sanitizedPrefixToMenuPath.Count > 0)
            {
                string bestKey = null;
                string bestPath = null;
                foreach (var kvp in sanitizedPrefixToMenuPath)
                {
                    string key = kvp.Key;
                    if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(kvp.Value))
                        continue;

                    if (string.Equals(menuToken, key, StringComparison.Ordinal)
                        || menuToken.StartsWith(key + "_", StringComparison.Ordinal))
                    {
                        if (bestKey == null || key.Length > bestKey.Length)
                        {
                            bestKey = key;
                            bestPath = kvp.Value;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(bestKey) && !string.IsNullOrWhiteSpace(bestPath))
                {
                    string remainder = menuToken.Length > bestKey.Length
                        ? menuToken.Substring(bestKey.Length).TrimStart('_')
                        : string.Empty;

                    string normalizedParent = NormalizeSlashPath(bestPath);
                    if (!string.IsNullOrWhiteSpace(remainder))
                    {
                        string remainderLabel = DecodeAsmVfTokenToWords(remainder);
                        if (!string.IsNullOrWhiteSpace(normalizedParent)
                            && !string.IsNullOrWhiteSpace(remainderLabel))
                        {
                            menuPath = normalizedParent;
                            displayName = remainderLabel;
                            return true;
                        }
                    }

                    if (TrySplitMenuPathForLabel(normalizedParent, out menuPath, out displayName))
                        return true;
                }
            }

            // Final fallback when no discoverable prefix exists: decode token into
            // a reasonable flat folder+label shape instead of deep underscore nesting.
            string[] words = SplitAsmVfTokenWords(menuToken);
            if (words.Length < 2)
                return false;

            menuPath = string.Join(" ", words.Take(words.Length - 1));
            displayName = words[words.Length - 1];
            return !string.IsNullOrWhiteSpace(menuPath) && !string.IsNullOrWhiteSpace(displayName);
        }

        private static bool TrySplitMenuPathForLabel(string fullPath, out string menuPath, out string displayName)
        {
            menuPath = string.Empty;
            displayName = string.Empty;

            if (string.IsNullOrWhiteSpace(fullPath))
                return false;

            var segments = fullPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return false;

            displayName = segments[segments.Length - 1];
            menuPath = segments.Length > 1
                ? string.Join("/", segments.Take(segments.Length - 1))
                : segments[0];

            return !string.IsNullOrWhiteSpace(menuPath) && !string.IsNullOrWhiteSpace(displayName);
        }

        private static string[] SplitAsmVfTokenWords(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return Array.Empty<string>();

            return token
                .Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToArray();
        }

        private static string DecodeAsmVfTokenToWords(string token)
        {
            var words = SplitAsmVfTokenWords(token);
            if (words.Length == 0)
                return string.Empty;

            return string.Join(" ", words);
        }

        private static bool TryInferMenuPathAndDisplayNameFromParamName(
            string paramName,
            out string menuPath,
            out string displayName)
        {
            menuPath = string.Empty;
            displayName = string.Empty;

            if (string.IsNullOrWhiteSpace(paramName))
                return false;

            string normalized = paramName.Replace('\\', '/').Trim();
            if (normalized.IndexOf('/') < 0)
                return false;

            var rawSegments = normalized.Split('/');
            var cleanSegments = new List<string>(rawSegments.Length);
            for (int i = 0; i < rawSegments.Length; i++)
            {
                string segment = NormalizeMenuPathSegment(rawSegments[i]);
                if (!string.IsNullOrEmpty(segment))
                    cleanSegments.Add(segment);
            }

            if (cleanSegments.Count < 2)
                return false;

            displayName = cleanSegments[cleanSegments.Count - 1];
            menuPath = string.Join("/", cleanSegments.Take(cleanSegments.Count - 1));

            return !string.IsNullOrEmpty(menuPath) && !string.IsNullOrEmpty(displayName);
        }

        private static void ScanMenuForParamLocations(
            VRCExpressionsMenu menu, string parentPath,
            Dictionary<string, string> paramToPath,
            HashSet<VRCExpressionsMenu> visited)
        {
            if (menu == null || !visited.Add(menu) || menu.controls == null) return;

            foreach (var control in menu.controls)
            {
                if (control == null) continue;

                // Main control parameter.
                if (!string.IsNullOrEmpty(control.parameter?.name)
                    && !paramToPath.ContainsKey(control.parameter.name))
                    paramToPath[control.parameter.name] = parentPath;

                // Sub-parameters (radial / 2-axis / 4-axis puppets).
                if (control.subParameters != null)
                    foreach (var sub in control.subParameters)
                        if (sub != null && !string.IsNullOrEmpty(sub.name)
                            && !paramToPath.ContainsKey(sub.name))
                            paramToPath[sub.name] = parentPath;

                // Recurse into submenus.
                if (control.type == VRCExpressionsMenu.Control.ControlType.SubMenu
                    && control.subMenu != null)
                {
                    string seg = NormalizeMenuPathSegment(control.name);
                    string childPath = string.IsNullOrEmpty(parentPath) ? seg
                        : string.IsNullOrEmpty(seg) ? parentPath
                        : parentPath + "/" + seg;
                    ScanMenuForParamLocations(control.subMenu, childPath, paramToPath, visited);
                }
            }
        }

        private static ParamTreeNode EnsureParamMenuNode(
            Dictionary<string, ParamTreeNode> nodeMap, string path)
        {
            if (nodeMap.TryGetValue(path, out var existing)) return existing;

            int slash = path.LastIndexOf('/');
            string parentPath = slash < 0 ? string.Empty : path.Substring(0, slash);
            string name       = slash < 0 ? path          : path.Substring(slash + 1);

            var parent = EnsureParamMenuNode(nodeMap, parentPath);
            var node   = new ParamTreeNode { Name = name, MenuPath = path };
            parent.Children.Add(node);
            nodeMap[path] = node;
            return node;
        }

        private static void SortParamTreeChildren(ParamTreeNode node)
        {
            // Folder nodes first, then param leaves, each group alphabetical.
            node.Children.Sort((a, b) =>
            {
                if (a.IsParam != b.IsParam) return a.IsParam ? 1 : -1;
                int byLabel = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return byLabel != 0 ? byLabel : string.Compare(
                    a.IsParam ? a.ParamName : a.MenuPath,
                    b.IsParam ? b.ParamName : b.MenuPath,
                    StringComparison.Ordinal);
            });
            foreach (var child in node.Children)
                if (!child.IsParam) SortParamTreeChildren(child);
        }
    }
}
