using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Editor
{
    internal readonly struct ASMLiteFullControllerReferenceSnapshot
    {
        internal ASMLiteFullControllerReferenceSnapshot(string controllerAssetPath, string menuAssetPath, string parametersAssetPath,
            string controllerMirrorPath, string menuMirrorPath, string parametersMirrorPath,
            int parametersArraySize, int controllersArraySize, int menusArraySize, MonoBehaviour target = null)
        {
            Target = target;
            ControllerAssetPath = controllerAssetPath ?? string.Empty;
            MenuAssetPath = menuAssetPath ?? string.Empty;
            ParametersAssetPath = parametersAssetPath ?? string.Empty;
            ControllerAssetGuid = AssetDatabase.AssetPathToGUID(ControllerAssetPath);
            MenuAssetGuid = AssetDatabase.AssetPathToGUID(MenuAssetPath);
            ParametersAssetGuid = AssetDatabase.AssetPathToGUID(ParametersAssetPath);
            ControllerMirrorGuid = AssetDatabase.AssetPathToGUID(controllerMirrorPath);
            MenuMirrorGuid = AssetDatabase.AssetPathToGUID(menuMirrorPath);
            ParametersMirrorGuid = AssetDatabase.AssetPathToGUID(parametersMirrorPath);
            ParametersArraySize = parametersArraySize;
            ControllersArraySize = controllersArraySize;
            MenusArraySize = menusArraySize;
        }

        internal MonoBehaviour Target { get; }
        internal string ControllerAssetPath { get; }
        internal string MenuAssetPath { get; }
        internal string ParametersAssetPath { get; }
        internal string ControllerAssetGuid { get; }
        internal string MenuAssetGuid { get; }
        internal string ParametersAssetGuid { get; }
        internal string ControllerMirrorGuid { get; }
        internal string MenuMirrorGuid { get; }
        internal string ParametersMirrorGuid { get; }
        internal int ParametersArraySize { get; }
        internal int ControllersArraySize { get; }
        internal int MenusArraySize { get; }
    }

    /// <summary>
    /// Centralizes VRCFury FullController reflection, serialized-property access,
    /// live repair, retargeting, and reference capture for ASM-Lite editor flows.
    /// </summary>
    internal static class ASMLiteFullControllerWiring
    {
        internal static event Action<MonoBehaviour, MonoBehaviour> LiveComponentLocalized;
        // A snapshot can outlive localization of an inherited component. Only follow
        // replacements made by this wiring service, never another feature on the host.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MonoBehaviour, MonoBehaviour> Localized = new();

        internal static bool TryRefreshLiveFullControllerWiring(GameObject root, ASMLiteComponent component, string contextLabel)
        {
            var result = TryRefreshLiveFullControllerWiringWithDiagnostics(root, component, contextLabel);
            if (!result.Success)
                Debug.LogError(result.ToLogString());

            return result.Success;
        }

        internal static ASMLiteBuildDiagnosticResult TryRefreshLiveFullControllerWiringWithDiagnostics(GameObject root, ASMLiteComponent component, string contextLabel)
        {
            if (root == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "root",
                    remediation: "Pass a valid ASM-Lite root GameObject before refreshing FullController wiring.",
                    message: $"[ASM-Lite] {contextLabel}: Cannot refresh live FullController wiring because the root object was null.");
            }


            return TryConfigurePrefabRoot(root, component);
        }

        internal static ASMLiteBuildDiagnosticResult TryWirePackageGeneratedAssetsWithDiagnostics(ASMLiteComponent component, string contextLabel)
        {
            if (component == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "component",
                    remediation: "Pass a valid ASMLiteComponent before wiring FullController references.");
            }


            var vfComponent = FindLiveVrcFuryComponent(component.gameObject);
            if (vfComponent == null)
            {
                var refreshResult = TryRefreshLiveFullControllerWiringWithDiagnostics(
                    component.gameObject,
                    component,
                    contextLabel + " Auto-Heal");
                if (!refreshResult.Success)
                    return refreshResult;

                vfComponent = FindLiveVrcFuryComponent(component.gameObject);
                if (vfComponent == null)
                {
                    return ASMLiteBuildDiagnosticResult.Fail(
                        code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                        contextPath: "VF.Model.VRCFury",
                        remediation: "Ensure the VRCFury component exists before applying FullController wiring.");
                }
            }

            var fxController = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ASMLiteAssetPaths.ResolveGeneratedPath(component, ASMLiteAssetPaths.FXController));
            var menu = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ASMLiteAssetPaths.ResolveGeneratedPath(component, ASMLiteAssetPaths.Menu));
            var parameters = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ASMLiteAssetPaths.ResolveGeneratedPath(component, ASMLiteAssetPaths.ExprParams));
            if (fxController == null || menu == null || parameters == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: ASMLiteAssetPaths.GeneratedDir,
                    remediation: "Regenerate ASM-Lite package assets before applying FullController wiring.",
                    message: "[ASM-Lite] Generated ASM-Lite assets are missing; FullController wiring cannot be applied.");
            }

            return TryEditLiveFullControllerWithDiagnostics(vfComponent, serializedVf =>
                TryApplyFullControllerAssetReferencesWithDiagnostics(serializedVf, component, fxController, menu, parameters));
        }

        internal static bool TryClearLiveFullControllerMenuPrefixOverride(ASMLiteComponent component)
        {
            var vfComponent = component != null ? FindLiveVrcFuryComponent(component.gameObject) : null;
            if (vfComponent == null)
                return false;

            return TryEditLiveFullControllerWithDiagnostics(vfComponent, serializedVf =>
            {
                var validation = ValidateSingleEnrollment(serializedVf);
                if (!validation.Success)
                    return validation;
                return TryClearMenuPrefixOverride(serializedVf, (MonoBehaviour)serializedVf.targetObject)
                    ? ASMLiteBuildDiagnosticResult.Pass()
                    : CreateCriticalPathDiagnostic(ASMLiteDriftProbe.MenuPrefixPath);
            }).Success;
        }

        private static bool TryClearMenuPrefixOverride(SerializedObject serializedVf, MonoBehaviour vfComponent)
        {
            var prefixProperty = serializedVf.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
            if (prefixProperty == null)
                return false;

            bool prefabOverrideBeforeWrite = PrefabUtility.IsPartOfPrefabInstance(vfComponent) && prefixProperty.prefabOverride;
            if (!TryWriteMenuPrefix(serializedVf, vfComponent, string.Empty))
                return false;

            prefixProperty = serializedVf.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
            if (prefixProperty == null)
                return false;

            if (prefabOverrideBeforeWrite && !string.IsNullOrEmpty(prefixProperty.stringValue))
            {
                PrefabUtility.RevertPropertyOverride(prefixProperty, InteractionMode.AutomatedAction);
                serializedVf.Update();
                prefixProperty = serializedVf.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
                if (prefixProperty == null)
                    return false;
            }

            if (!string.IsNullOrEmpty(prefixProperty.stringValue) && !TryWriteMenuPrefix(serializedVf, vfComponent, string.Empty))
                return false;

            prefixProperty = serializedVf.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
            return prefixProperty != null && string.IsNullOrEmpty(prefixProperty.stringValue);
        }

        private static bool TryWriteMenuPrefix(SerializedObject serializedVf, MonoBehaviour vfComponent, string value)
        {
            string targetValue = value ?? string.Empty;
            var prefixProperty = serializedVf?.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
            if (prefixProperty == null)
                return false;

            prefixProperty.stringValue = targetValue;
            serializedVf.ApplyModifiedPropertiesWithoutUndo();
            TrySetMenuPrefixDirect(vfComponent, targetValue);
            if (PrefabUtility.IsPartOfPrefabInstance(vfComponent))
                PrefabUtility.RecordPrefabInstancePropertyModifications(vfComponent);
            EditorUtility.SetDirty(vfComponent);
            serializedVf.Update();
            prefixProperty = serializedVf.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
            return prefixProperty != null && string.Equals(prefixProperty.stringValue, targetValue, StringComparison.Ordinal);
        }

        private static bool TrySetMenuPrefixDirect(MonoBehaviour vfComponent, string value)
        {
            if (vfComponent == null)
                return false;

            var contentMember = FindFieldOrProperty(vfComponent.GetType(), "content");
            if (contentMember == null)
                return false;

            object content = GetMemberValue(contentMember, vfComponent);
            if (content == null)
                return false;

            var menusMember = FindFieldOrProperty(content.GetType(), "menus");
            if (menusMember == null)
                return false;

            object menusObject = GetMemberValue(menusMember, content);
            if (!(menusObject is IList menus) || menus.Count == 0)
                return false;

            object menuEntry = menus[0];
            if (menuEntry == null)
                return false;

            var prefixMember = FindFieldOrProperty(menuEntry.GetType(), "prefix");
            if (prefixMember == null)
                return false;

            SetMemberValue(prefixMember, menuEntry, value ?? string.Empty);
            menus[0] = menuEntry;
            SetMemberValue(menusMember, content, menusObject);
            SetMemberValue(contentMember, vfComponent, content);
            return true;
        }

        private static MemberInfo FindFieldOrProperty(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return type?.GetField(name, flags) ?? (MemberInfo)type?.GetProperty(name, flags);
        }

        private static object GetMemberValue(MemberInfo member, object target)
        {
            if (member is FieldInfo field)
                return field.GetValue(target);
            if (member is PropertyInfo property && property.CanRead)
                return property.GetValue(target, null);
            return null;
        }

        private static bool SetMemberValue(MemberInfo member, object target, object value)
        {
            if (member is FieldInfo field)
            {
                field.SetValue(target, value);
                return true;
            }

            if (member is PropertyInfo property && property.CanWrite)
            {
                property.SetValue(target, value, null);
                return true;
            }

            return false;
        }

        internal static bool HasLiveVrcFuryComponent(ASMLiteComponent component)
        {
            return component != null
                && (FindLiveVrcFuryComponent(component.gameObject, out bool ambiguous) != null || ambiguous);
        }

        internal static ASMLiteBuildDiagnosticResult TrySyncLiveMenuPrefixWithDiagnostics(ASMLiteComponent component)
        {
            if (component == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                    contextPath: "component",
                    remediation: "Pass a valid ASMLiteComponent before syncing install path wiring.");
            }

            var vfComponent = FindLiveVrcFuryComponent(component.gameObject);
            if (vfComponent == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                    contextPath: "VF.Model.VRCFury",
                    remediation: "Ensure a live VRCFury component exists before syncing install-prefix wiring.");
            }

            return TryEditLiveFullControllerWithDiagnostics(vfComponent, serializedVf =>
            {
                var validation = ValidateSingleEnrollment(serializedVf);
                return validation.Success
                    ? ASMLiteFullControllerInstallPathHelper.TryApplyMenuPrefixWithDiagnostics(serializedVf, component)
                    : validation;
            });
        }

        internal static ASMLiteBuildDiagnosticResult TryRetargetLiveFullControllerGeneratedAssetsWithDiagnostics(
            ASMLiteComponent component,
            string generatedDir,
            string contextLabel)
        {
            if (component == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "component",
                    remediation: "Pass a valid ASM-Lite component before retargeting live FullController references.",
                    message: $"[ASM-Lite] {contextLabel}: ASM-Lite component was null while retargeting live FullController references.");
            }

            string normalizedDir = string.IsNullOrWhiteSpace(generatedDir)
                ? string.Empty
                : generatedDir.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrWhiteSpace(normalizedDir))
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "generatedDir",
                    remediation: "Pass a valid generated-assets directory before retargeting live FullController references.",
                    message: $"[ASM-Lite] {contextLabel}: Generated-assets directory was blank while retargeting live FullController references.");
            }

            var fxController = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(normalizedDir + "/" + System.IO.Path.GetFileName(ASMLiteAssetPaths.FXController));
            var menu = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(normalizedDir + "/" + System.IO.Path.GetFileName(ASMLiteAssetPaths.Menu));
            var parameters = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(normalizedDir + "/" + System.IO.Path.GetFileName(ASMLiteAssetPaths.ExprParams));
            if (fxController == null || menu == null || parameters == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: normalizedDir,
                    remediation: "Ensure the generated FX controller, menu, and expression-parameters assets exist before retargeting live FullController references.",
                    message: $"[ASM-Lite] {contextLabel}: Required generated assets were missing under '{normalizedDir}' while retargeting live FullController references.");
            }

            var vfComponent = FindLiveVrcFuryComponent(component.gameObject, out bool ambiguous, normalizedDir);
            if (ambiguous)
                return AmbiguousFullController();
            if (vfComponent == null)
            {
                var refreshResult = TryRefreshLiveFullControllerWiringWithDiagnostics(component.gameObject, component, contextLabel);
                if (!refreshResult.Success)
                    return refreshResult;
                vfComponent = FindLiveVrcFuryComponent(component.gameObject);
            }
            try
            {
                string controllerPath = normalizedDir + "/" + System.IO.Path.GetFileName(ASMLiteAssetPaths.FXController);
                string fullPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", controllerPath));
                if (ASMLiteBuilder.CountDanglingLocalFileIds(System.IO.File.ReadAllText(fullPath)) > 0)
                {
                    var avatar = component.GetComponentInParent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                    if (!ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(avatar, normalizedDir))
                        return ASMLiteBuildDiagnosticResult.Fail(
                            ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed, controllerPath,
                            "Rebuild the avatar's own working graph before retargeting. Preserve package templates and unrelated assets.",
                            $"[ASM-Lite] {contextLabel}: Refusing to repair a corrupted controller outside the avatar-owned working graph.");

                    // Use the existing staged build, not an empty in-place repair that loses payload ownership.
                    var repairResult = ASMLiteBuilder.TryBuildWithDiagnostics(component, out _);
                    if (!repairResult.Success)
                        return repairResult;
                    fxController = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(controllerPath);
                    menu = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(normalizedDir + "/" + System.IO.Path.GetFileName(ASMLiteAssetPaths.Menu));
                    parameters = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(normalizedDir + "/" + System.IO.Path.GetFileName(ASMLiteAssetPaths.ExprParams));
                    vfComponent = FindLiveVrcFuryComponent(component.gameObject);
                    if (fxController == null || menu == null || parameters == null)
                        return CreateCriticalPathDiagnostic(controllerPath);
                }
            }
            catch (Exception ex)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed, normalizedDir,
                    "Restore the avatar-owned generated graph before retrying retarget.",
                    $"[ASM-Lite] {contextLabel}: Generated controller validation or staged repair failed. {ex.Message}");
            }
            // Localize and retarget in one edit so native Undo/Redo preserves the
            // final avatar-local references, not an intermediate package wiring.
            if (vfComponent == null)
                return CreateCriticalPathDiagnostic("VF.Model.VRCFury component");

            var applyResult = TryEditLiveFullControllerWithDiagnostics(vfComponent, serializedVf =>
                TryApplyFullControllerAssetReferencesWithDiagnostics(serializedVf, component, fxController, menu, parameters));
            if (!applyResult.Success)
                return applyResult;

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return ASMLiteBuildDiagnosticResult.Pass();
        }

        internal static ASMLiteBuildDiagnosticResult TryCaptureLiveFullControllerReferenceSnapshot(
            ASMLiteComponent component,
            string contextLabel,
            out ASMLiteFullControllerReferenceSnapshot snapshot)
        {
            snapshot = default;
            if (component == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "component",
                    remediation: "Pass a valid ASM-Lite component before capturing live FullController references.",
                    message: $"[ASM-Lite] {contextLabel}: ASM-Lite component was null while capturing live FullController references.");
            }

            var vfComponent = FindLiveVrcFuryComponent(component.gameObject, out bool ambiguous);
            if (ambiguous)
                return AmbiguousFullController();
            if (vfComponent == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "VF.Model.VRCFury component",
                    remediation: "Ensure the live VRCFury component exists before capturing FullController references.",
                    message: $"[ASM-Lite] {contextLabel}: Live VF.Model.VRCFury component was missing while capturing FullController references.");
            }

            var serializedVf = new SerializedObject(vfComponent);
            serializedVf.Update();
            var validation = ValidateSingleEnrollment(serializedVf);
            if (!validation.Success)
                return validation;

            var controllerProperty = serializedVf.FindProperty(ASMLiteDriftProbe.ControllerObjectRefPath);
            var menuProperty = serializedVf.FindProperty(ASMLiteDriftProbe.MenuObjectRefPath);
            var parametersProperty = FindWritableObjectReferenceProperty(
                serializedVf,
                ASMLiteDriftProbe.ParametersObjectRefPath,
                ASMLiteDriftProbe.ParameterObjectRefPath,
                ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            int parametersArraySize = serializedVf.FindProperty(ASMLiteDriftProbe.ParametersArrayPath).arraySize;
            int controllersArraySize = serializedVf.FindProperty(ASMLiteDriftProbe.ControllersArrayPath).arraySize;
            int menusArraySize = serializedVf.FindProperty(ASMLiteDriftProbe.MenuArrayPath).arraySize;
            if ((controllerProperty == null && controllersArraySize != 0)
                || (menuProperty == null && menusArraySize != 0)
                || (parametersProperty == null && parametersArraySize != 0))
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: ASMLiteDriftProbe.ParameterFallbackGroupKey,
                    remediation: "Ensure critical FullController object-reference paths remain available before capturing live references.",
                    message: $"[ASM-Lite] {contextLabel}: Critical FullController reference paths were missing while capturing live references.");
            }

            string MirrorPath(string path) => AssetDatabase.GetAssetPath(serializedVf.FindProperty(path).objectReferenceValue) ?? string.Empty;
            string controllerMirror = MirrorPath(ASMLiteDriftProbe.ControllerMirrorPath);
            string menuMirror = MirrorPath(ASMLiteDriftProbe.MenuMirrorPath);
            string parametersMirror = MirrorPath(ASMLiteDriftProbe.ParametersMirrorPath);
            snapshot = new ASMLiteFullControllerReferenceSnapshot(
                controllerProperty == null ? controllerMirror : AssetDatabase.GetAssetPath(controllerProperty.objectReferenceValue),
                menuProperty == null ? menuMirror : AssetDatabase.GetAssetPath(menuProperty.objectReferenceValue),
                parametersProperty == null ? parametersMirror : AssetDatabase.GetAssetPath(parametersProperty.objectReferenceValue),
                controllerMirror, menuMirror, parametersMirror, parametersArraySize, controllersArraySize, menusArraySize, vfComponent);
            return ASMLiteBuildDiagnosticResult.Pass();
        }

        internal static ASMLiteBuildDiagnosticResult TryRestoreLiveFullControllerReferenceSnapshot(
            ASMLiteComponent component,
            ASMLiteFullControllerReferenceSnapshot snapshot,
            string contextLabel)
        {
            // The replacement graph may already be deleted. Its now-null references
            // cannot identify the owner; use only the instance we captured or localized.
            var vfComponent = snapshot.Target;
            if (!ReferenceEquals(vfComponent, null) && vfComponent == null)
                Localized.TryGetValue(vfComponent, out vfComponent);
            if (component == null || vfComponent == null || vfComponent.gameObject != component.gameObject)
                return CreateCriticalPathDiagnostic("VF.Model.VRCFury component");

            string[] paths = { snapshot.ControllerAssetPath, snapshot.MenuAssetPath, snapshot.ParametersAssetPath,
                ASMLiteDriftProbe.ControllerMirrorPath, ASMLiteDriftProbe.MenuMirrorPath, ASMLiteDriftProbe.ParametersMirrorPath };
            string[] guids = { snapshot.ControllerAssetGuid, snapshot.MenuAssetGuid, snapshot.ParametersAssetGuid,
                snapshot.ControllerMirrorGuid, snapshot.MenuMirrorGuid, snapshot.ParametersMirrorGuid };
            var references = new UnityEngine.Object[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                if (string.IsNullOrEmpty(guids[i]))
                    continue;
                references[i] = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (references[i] == null)
                    return ASMLiteBuildDiagnosticResult.Fail(
                        ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed, paths[i],
                        "Restore the captured asset identity before retrying reference rollback.",
                        $"[ASM-Lite] {contextLabel}: A captured FullController asset could not be restored.");
            }

            var result = TryEditLiveFullControllerWithDiagnostics(vfComponent, serializedVf =>
            {
                var validation = ValidateSingleEnrollment(serializedVf);
                if (!validation.Success)
                    return validation;
                if (!EnsureArraySizeStrict(serializedVf, ASMLiteDriftProbe.ControllersArrayPath, snapshot.ControllersArraySize)
                    || !EnsureArraySizeStrict(serializedVf, ASMLiteDriftProbe.MenuArrayPath, snapshot.MenusArraySize)
                    || !EnsureArraySizeStrict(serializedVf, ASMLiteDriftProbe.ParametersArrayPath, snapshot.ParametersArraySize)
                    || (snapshot.ControllersArraySize != 0 && !SetObjectReferenceStrict(serializedVf, ASMLiteDriftProbe.ControllerObjectRefPath, references[0]))
                    || (snapshot.MenusArraySize != 0 && !SetObjectReferenceStrict(serializedVf, ASMLiteDriftProbe.MenuObjectRefPath, references[1]))
                    || (snapshot.ParametersArraySize != 0 && !SetAnyObjectReferenceStrict(serializedVf,
                        new[] { ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteDriftProbe.ParameterObjectRefPath,
                            ASMLiteDriftProbe.ParameterLegacyObjectRefPath }, references[2]))
                    || !SetObjectReferenceStrict(serializedVf, ASMLiteDriftProbe.ControllerMirrorPath, references[3])
                    || !SetObjectReferenceStrict(serializedVf, ASMLiteDriftProbe.MenuMirrorPath, references[4])
                    || !SetObjectReferenceStrict(serializedVf, ASMLiteDriftProbe.ParametersMirrorPath, references[5]))
                    return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ParameterFallbackGroupKey);
                return ASMLiteBuildDiagnosticResult.Pass();
            });
            if (result.Success)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return result;
        }

        internal static void ConfigurePrefabRoot(GameObject root, ASMLiteComponent component)
        {
            if (root == null)
                return;
 
            var result = TryConfigurePrefabRoot(root, component);
            if (!result.Success)
                Debug.LogWarning(result.ToLogString());
        }

        private static ASMLiteBuildDiagnosticResult TryConfigurePrefabRoot(GameObject root, ASMLiteComponent component)
        {
            var vfComponent = FindLiveVrcFuryComponent(root, out bool ambiguous);
            if (ambiguous)
                return AmbiguousFullController();

            var vfType = FindTypeByFullName("VF.Model.VRCFury");
            var fullControllerType = FindTypeByFullName("VF.Model.Feature.FullController");
            if (vfType == null || fullControllerType == null)
                return CreateCriticalPathDiagnostic("VF.Model.Feature.FullController");

            string directory = ASMLiteAssetPaths.ResolveGeneratedDirectory(component);
            var fxController = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ASMLiteAssetPaths.InGeneratedDirectory(directory, ASMLiteAssetPaths.FXController));
            var menu = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ASMLiteAssetPaths.InGeneratedDirectory(directory, ASMLiteAssetPaths.Menu));
            var parameters = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ASMLiteAssetPaths.InGeneratedDirectory(directory, ASMLiteAssetPaths.ExprParams));
            if (fxController == null || menu == null || parameters == null)
                return ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    directory, "Regenerate ASM-Lite assets before configuring FullController wiring.",
                    "[ASM-Lite] Generated ASM-Lite assets were missing while wiring FullController.");

            bool added = vfComponent == null;
            if (added)
                vfComponent = root.AddComponent(vfType) as MonoBehaviour;
            if (vfComponent == null)
                return CreateCriticalPathDiagnostic("VF.Model.VRCFury component");

            var result = TryEditLiveFullControllerWithDiagnostics(vfComponent, serialized =>
            {
                if (added)
                {
                    var content = serialized.FindProperty("content");
                    if (content?.propertyType != SerializedPropertyType.ManagedReference)
                        return CreateCriticalPathDiagnostic("content");
                    content.managedReferenceValue = Activator.CreateInstance(fullControllerType, true);
                }

                return TryApplyFullControllerAssetReferencesWithDiagnostics(serialized, component, fxController, menu, parameters);
            });
            if (added && !result.Success)
                UnityEngine.Object.DestroyImmediate(vfComponent);
            return result;
        }


        private static ASMLiteBuildDiagnosticResult ValidateSingleEnrollment(SerializedObject serialized)
        {
            var probe = ASMLiteDriftProbe.ValidateCriticalFullControllerWritePaths(serialized);
            if (!probe.Success)
                return probe.ToDiagnosticResult();

            foreach (string path in new[] { ASMLiteDriftProbe.ControllersArrayPath,
                ASMLiteDriftProbe.MenuArrayPath, ASMLiteDriftProbe.ParametersArrayPath })
            {
                var array = serialized.FindProperty(path);
                if (!array.isArray)
                    return CreateCriticalPathDiagnostic(path);
                if (array.arraySize > 1)
                    return ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                        path, "Move additional registrations to a separate FullController before retrying.",
                        $"[ASM-Lite] Refusing to overwrite multiple FullController registrations at {path}.");
            }
            return ASMLiteBuildDiagnosticResult.Pass();
        }

        internal static ASMLiteBuildDiagnosticResult TryApplyFullControllerAssetReferencesWithDiagnostics(
            SerializedObject serializedVfComponent,
            ASMLiteComponent component,
            UnityEngine.Object fxController,
            UnityEngine.Object menu,
            UnityEngine.Object parameters)
        {
            if (serializedVfComponent != null
                && PrefabUtility.IsPartOfPrefabInstance(serializedVfComponent.targetObject)
                && PrefabUtility.GetCorrespondingObjectFromSource(serializedVfComponent.targetObject) != null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "VF.Model.VRCFury prefab instance",
                    remediation: "Use ASM-Lite's live wiring path to create instance-owned feature data; do not write VRCFury prefab feature overrides.");
            }

            var validation = ValidateSingleEnrollment(serializedVfComponent);
            if (!validation.Success)
                return validation;

            if (!EnsureArraySizeStrict(serializedVfComponent, ASMLiteDriftProbe.ControllersArrayPath, 1))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ControllersArrayPath);

            if (!SetObjectReferenceStrict(serializedVfComponent, ASMLiteDriftProbe.ControllerObjectRefPath, fxController))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ControllerObjectRefPath);

            if (!SetIntStrict(serializedVfComponent, ASMLiteDriftProbe.ControllerTypePath, 5))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ControllerTypePath);

            if (!EnsureArraySizeStrict(serializedVfComponent, ASMLiteDriftProbe.MenuArrayPath, 1))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.MenuArrayPath);

            if (!SetObjectReferenceStrict(serializedVfComponent, ASMLiteDriftProbe.MenuObjectRefPath, menu))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.MenuObjectRefPath);

            var prefixResult = TryApplyMenuPrefixForFullControllerAssetWiring(serializedVfComponent, component);
            if (!prefixResult.Success)
                return prefixResult;

            // VRCFury consumes FullController parameter registrations from prms.
            // Keep this populated so merged menu controls (ASMLite_Ctrl triggers)
            // always resolve against merged parameters at build time.
            if (!EnsureArraySizeStrict(serializedVfComponent, ASMLiteDriftProbe.ParametersArrayPath, 1))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ParametersArrayPath);

            if (!SetAnyObjectReferenceStrict(
                    serializedVfComponent,
                    new[]
                    {
                        ASMLiteDriftProbe.ParametersObjectRefPath,
                        ASMLiteDriftProbe.ParameterObjectRefPath,
                        ASMLiteDriftProbe.ParameterLegacyObjectRefPath,
                    },
                    parameters))
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Drift.MissingParameterFallbackGroup,
                    contextPath: ASMLiteDriftProbe.ParameterFallbackGroupKey,
                    remediation: "Expose at least one parameter reference path in FullController: parameters.objRef, parameter.objRef, or objRef.");
            }

            if (!SetObjectReferenceStrict(serializedVfComponent, ASMLiteDriftProbe.ControllerMirrorPath, fxController))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ControllerMirrorPath);

            if (!SetObjectReferenceStrict(serializedVfComponent, ASMLiteDriftProbe.MenuMirrorPath, menu))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.MenuMirrorPath);

            if (!SetObjectReferenceStrict(serializedVfComponent, ASMLiteDriftProbe.ParametersMirrorPath, parameters))
                return CreateCriticalPathDiagnostic(ASMLiteDriftProbe.ParametersMirrorPath);

            bool ok = true;

            ok &= EnsureArraySize(serializedVfComponent, "content.smoothedPrms", 0, required: true);
            ok &= EnsureArraySize(serializedVfComponent, "content.globalParams", 1, required: true);
            ok &= SetString(serializedVfComponent, "content.globalParams.Array.data[0]", "*", required: true);
            // Newer VRCFury schemas expose this flag and need it so unsaved/non-synced
            // Clear Preset defaults remain globally addressable. Older reflected test
            // schemas may not have the field yet, so treat it as optional.
            ok &= SetBool(serializedVfComponent, "content.allNonsyncedAreGlobal", true, required: false);
            ok &= SetBool(serializedVfComponent, "content.ignoreSaved", false, required: false);

            if (!ok)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "content.globalParams",
                    remediation: "Update ASM-Lite FullController non-critical mapping for this VRCFury schema.",
                    message: "[ASM-Lite] FullController wiring completed with missing non-critical fields. Check VRCFury schema compatibility.");
            }

            return ASMLiteBuildDiagnosticResult.Pass();
        }

        private static ASMLiteBuildDiagnosticResult TryApplyMenuPrefixForFullControllerAssetWiring(
            SerializedObject serializedVfComponent,
            ASMLiteComponent component)
        {
            if (component != null && PrefabUtility.IsPartOfPrefabInstance(component.gameObject))
            {
                var probeResult = ASMLiteDriftProbe.ValidateInstallPrefixWritePath(serializedVfComponent);
                if (!probeResult.Success)
                    return probeResult.ToDiagnosticResult();

                var prefixProperty = serializedVfComponent.FindProperty(ASMLiteDriftProbe.MenuPrefixPath);
                if (prefixProperty == null)
                {
                    return ASMLiteBuildDiagnosticResult.Fail(
                        code: ASMLiteDiagnosticCodes.Drift.MissingMenuPrefixPath,
                        contextPath: ASMLiteDriftProbe.MenuPrefixPath,
                        remediation: "Update VRCFury FullController schema mapping so menu prefix write path remains available.");
                }

                prefixProperty.stringValue = string.Empty;
                return ASMLiteBuildDiagnosticResult.Pass();
            }

            return ASMLiteFullControllerInstallPathHelper.TryApplyMenuPrefixWithDiagnostics(serializedVfComponent, component);
        }

        internal static Type FindTypeByFullName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
                return null;

            Type firstMatch = null;
            Type nonTestMatch = null;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                var asm = assemblies[i];
                if (asm == null)
                    continue;

                var t = asm.GetType(fullName, throwOnError: false);
                if (t == null)
                    continue;

                firstMatch ??= t;

                string asmName = asm.GetName()?.Name ?? string.Empty;
                bool isTestAssembly = asmName.IndexOf("Test", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!isTestAssembly)
                    nonTestMatch ??= t;

                if (string.Equals(asmName, "VRCFury", StringComparison.Ordinal)
                    || asmName.StartsWith("VRCFury.", StringComparison.Ordinal))
                {
                    return t;
                }
            }

            return nonTestMatch ?? firstMatch;
        }

        private static ASMLiteBuildDiagnosticResult TryEditLiveFullControllerWithDiagnostics(
            MonoBehaviour vfComponent,
            Func<SerializedObject, ASMLiteBuildDiagnosticResult> edit)
        {
            // VRCFury reverts inherited feature overrides before cloning an avatar.
            // Replace only this component with an instance-owned serialized copy;
            // keep the ASM-Lite/ancestor prefab connections and source assets intact.
            bool inherited = PrefabUtility.IsPartOfPrefabInstance(vfComponent)
                && PrefabUtility.GetCorrespondingObjectFromSource(vfComponent) != null;
            int undoGroup = -1;
            try
            {
                var writable = vfComponent;
                if (inherited)
                {
                    Undo.IncrementCurrentGroup();
                    undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName("Localize ASM-Lite VRCFury Wiring");
                    writable = Undo.AddComponent(vfComponent.gameObject, vfComponent.GetType()) as MonoBehaviour;
                    EditorUtility.CopySerialized(vfComponent, writable);
                }

                using var serializedVf = new SerializedObject(writable);
                serializedVf.Update();
                var result = HasLegacyFeatures(serializedVf)
                    ? ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                        "VF.Model.VRCFury legacy features", "Move legacy features to a separate VRCFury component before retrying.",
                        "[ASM-Lite] Refusing to rewrite a FullController that also carries legacy VRCFury features.")
                    : edit(serializedVf);
                if (!result.Success)
                {
                    if (undoGroup >= 0)
                        Undo.RevertAllDownToGroup(undoGroup);
                    return result;
                }

                serializedVf.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(writable);
                if (inherited)
                {
                    Undo.DestroyObjectImmediate(vfComponent);
                    Undo.CollapseUndoOperations(undoGroup);
                    Undo.IncrementCurrentGroup();
                    Localized.Remove(vfComponent);
                    Localized.Add(vfComponent, writable);
                    LiveComponentLocalized?.Invoke(vfComponent, writable);
                }
                return result;
            }
            catch (Exception ex)
            {
                if (undoGroup >= 0)
                    Undo.RevertAllDownToGroup(undoGroup);
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    contextPath: "VF.Model.VRCFury instance-owned wiring",
                    remediation: "Keep the original prefab feature data intact and retry after fixing the wiring error.",
                    message: $"[ASM-Lite] Could not prepare instance-owned FullController wiring: {ex.Message}");
            }
        }

        internal static MonoBehaviour FindLiveVrcFuryComponent(GameObject root)
            => FindLiveVrcFuryComponent(root, out _);

        private static MonoBehaviour FindLiveVrcFuryComponent(GameObject root, out bool ambiguous, string targetDirectory = null)
        {
            ambiguous = false;
            if (root == null)
                return null;

            MonoBehaviour selected = null;
            string ownerDirectory = null;

            bool OwnsController(SerializedProperty property)
            {
                string path = ReadAssetReferencePath(property);
                if (path == ASMLiteAssetPaths.FXController)
                    return true;
                if (!ASMLiteGeneratedOwnershipPolicy.PathStartsWith(path, ASMLiteGeneratedOwnershipPolicy.VendorizedGeneratedAssetsRoot)
                    || Path.GetFileName(path) != Path.GetFileName(ASMLiteAssetPaths.FXController))
                    return false;

                if (ownerDirectory == null)
                {
                    var avatar = root.GetComponentInParent<VRCAvatarDescriptor>(true);
                    ownerDirectory = avatar == null ? string.Empty : Path.GetDirectoryName(
                        ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(avatar)).Replace('\\', '/');
                }
                string directory = Path.GetDirectoryName(path).Replace('\\', '/');
                string folder = Path.GetFileName(directory);
                return ownerDirectory.Length != 0
                    && Path.GetDirectoryName(directory).Replace('\\', '/') == ownerDirectory
                    && (folder == "WorkingAssets" || folder == "GeneratedAssets"
                        // During promotion the old registration points to the retained graph by GUID.
                        || System.Text.RegularExpressions.Regex.IsMatch(folder, @"^GeneratedAssets__(backup|legacy)__[0-9a-f]{8}$"));
            }

            foreach (var behavior in root.GetComponents<MonoBehaviour>())
            {
                if (!IsVrcFuryComponent(behavior))
                    continue;

                using var serialized = new SerializedObject(behavior);
                var controllers = serialized.FindProperty(ASMLiteDriftProbe.ControllersArrayPath);
                if (GetFullControllerContent(serialized) == null
                    && !(controllers?.isArray == true
                        && serialized.FindProperty(ASMLiteDriftProbe.MenuArrayPath)?.isArray == true
                        && serialized.FindProperty(ASMLiteDriftProbe.ParametersArrayPath)?.isArray == true))
                    continue;

                bool owned = OwnsController(serialized.FindProperty(ASMLiteDriftProbe.ControllerMirrorPath));
                if (controllers?.isArray == true)
                {
                    for (int i = 0; !owned && i < controllers.arraySize; i++)
                        owned = OwnsController(controllers.GetArrayElementAtIndex(i).FindPropertyRelative("controller.objRef"));
                }
                if (!owned && targetDirectory != null)
                {
                    // Retargeting may be repeated against an explicit destination. A lone
                    // reference to its controller does not identify its enrollment.
                    bool Targets(string path, string template)
                        => ReadAssetReferencePath(serialized.FindProperty(path))
                            == ASMLiteAssetPaths.InGeneratedDirectory(targetDirectory, template);

                    owned = Targets(ASMLiteDriftProbe.ControllerObjectRefPath, ASMLiteAssetPaths.FXController)
                        && Targets(ASMLiteDriftProbe.MenuObjectRefPath, ASMLiteAssetPaths.Menu)
                        && (Targets(ASMLiteDriftProbe.ParametersObjectRefPath, ASMLiteAssetPaths.ExprParams)
                            || Targets(ASMLiteDriftProbe.ParameterObjectRefPath, ASMLiteAssetPaths.ExprParams)
                            || Targets(ASMLiteDriftProbe.ParameterLegacyObjectRefPath, ASMLiteAssetPaths.ExprParams));
                }
                if (!owned)
                {
                    var original = PrefabUtility.GetCorrespondingObjectFromOriginalSource(behavior);
                    if (original == null || AssetDatabase.GetAssetPath(original) != ASMLiteAssetPaths.Prefab
                        || GetFullControllerContent(serialized) == null)
                        continue;
                }

                if (selected != null)
                {
                    ambiguous = true;
                    return null;
                }
                selected = behavior;
            }

            return selected;
        }

        private static ASMLiteBuildDiagnosticResult AmbiguousFullController()
            => ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                "VF.Model.VRCFury component", "Keep one ASM-Lite FullController registration before retrying.",
                "[ASM-Lite] Multiple ASM-Lite FullControllers were found on the same object; no wiring was changed.");

        internal static bool IsVrcFuryComponent(MonoBehaviour behavior)
            => behavior != null && behavior.GetType().FullName == "VF.Model.VRCFury";

        internal static SerializedProperty GetFullControllerContent(SerializedObject serialized)
        {
            var content = serialized.FindProperty("content");
            return content?.propertyType == SerializedPropertyType.ManagedReference
                && content.managedReferenceValue?.GetType().FullName == "VF.Model.Feature.FullController"
                ? content : null;
        }

        internal static bool HasLegacyFeatures(SerializedObject serialized)
            => HasEntries(serialized.FindProperty("config.features")) || HasEntries(serialized.FindProperty("features"));

        private static bool HasEntries(SerializedProperty property)
            => property != null && (!property.isArray || property.arraySize != 0);

        internal static string ReadAssetReferencePath(SerializedProperty property)
        {
            var asset = property?.propertyType == SerializedPropertyType.ObjectReference
                ? property.objectReferenceValue : null;
            return asset != null && AssetDatabase.IsMainAsset(asset) ? AssetDatabase.GetAssetPath(asset) : string.Empty;
        }

        private static SerializedProperty FindWritableObjectReferenceProperty(SerializedObject serializedObject, params string[] candidatePaths)
        {
            if (serializedObject == null || candidatePaths == null)
                return null;

            for (int i = 0; i < candidatePaths.Length; i++)
            {
                string path = candidatePaths[i];
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                var property = serializedObject.FindProperty(path);
                if (property != null && property.propertyType == SerializedPropertyType.ObjectReference)
                    return property;
            }

            return null;
        }

        private static ASMLiteBuildDiagnosticResult CreateCriticalPathDiagnostic(string path)
        {
            string code = string.Equals(path, ASMLiteDriftProbe.MenuPrefixPath, StringComparison.Ordinal)
                ? ASMLiteDiagnosticCodes.Drift.MissingMenuPrefixPath
                : ASMLiteDiagnosticCodes.Drift.MissingRequiredPath;

            return ASMLiteBuildDiagnosticResult.Fail(
                code: code,
                contextPath: path,
                remediation: "Update ASM-Lite FullController path mapping for this VRCFury schema before applying writes.");
        }

        private static bool EnsureArraySizeStrict(SerializedObject so, string path, int size)
        {
            var prop = so?.FindProperty(path);
            if (prop == null || !prop.isArray)
                return false;

            prop.arraySize = size;
            return true;
        }

        private static bool SetObjectReferenceStrict(SerializedObject so, string path, UnityEngine.Object value)
        {
            var prop = so?.FindProperty(path);
            if (prop == null)
                return false;

            prop.objectReferenceValue = value;
            return true;
        }

        private static bool SetAnyObjectReferenceStrict(SerializedObject so, string[] candidatePaths, UnityEngine.Object value)
        {
            if (candidatePaths == null || candidatePaths.Length == 0)
                return false;

            for (int i = 0; i < candidatePaths.Length; i++)
            {
                var path = candidatePaths[i];
                if (string.IsNullOrEmpty(path))
                    continue;

                var prop = so?.FindProperty(path);
                if (prop == null)
                    continue;

                prop.objectReferenceValue = value;
                return true;
            }

            return false;
        }

        private static bool SetIntStrict(SerializedObject so, string path, int value)
        {
            var prop = so?.FindProperty(path);
            if (prop == null)
                return false;

            prop.intValue = value;
            return true;
        }

        private static bool EnsureArraySize(SerializedObject so, string path, int size, bool required)
        {
            var prop = so.FindProperty(path);
            if (prop == null || !prop.isArray)
                return MissingField(path, required);

            prop.arraySize = size;
            return true;
        }

        private static bool SetString(SerializedObject so, string path, string value, bool required)
        {
            var prop = so.FindProperty(path);
            if (prop == null)
                return MissingField(path, required);

            prop.stringValue = value ?? string.Empty;
            return true;
        }

        private static bool SetBool(SerializedObject so, string path, bool value, bool required)
        {
            var prop = so.FindProperty(path);
            if (prop == null)
                return MissingField(path, required);

            prop.boolValue = value;
            return true;
        }

        private static bool MissingField(string path, bool required)
        {
            if (required)
                Debug.LogError($"[ASM-Lite] Expected VRCFury FullController field was not found: '{path}'.");
            return !required;
        }
    }
}
