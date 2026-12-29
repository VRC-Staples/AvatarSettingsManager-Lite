// Add ASM_LITE_VERBOSE to Edit > Project Settings > Player > Scripting Define Symbols
// to enable verbose build logging throughout this file.

using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ASMLite;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

namespace ASMLite.Editor
{
    /// <summary>
    /// ASMLiteBuilder: static editor utility for build-time generated-asset output.
    ///
    /// Authoring builds generate persistent FullController assets. SDK preprocessing
    /// uses the same driver and schema planning on VRCFury's merged output only.
    ///
    /// Control trigger model: one shared local Int param (ASMLite_Ctrl) for all slots,
    /// with encoded values (slot-1)*3+1/2/3 for Save/Load/Clear.
    ///
    /// Normal Build() flow ends after generated assets are rebuilt and saved.
    /// Runtime application is handled by downstream VRCFury FullController wiring,
    /// not by direct descriptor mutation in this method.
    ///
    /// Parameter discovery reads avDesc.expressionParameters and consumes names as
    /// opaque canonical identifiers (no renaming), while filtering empty entries and
    /// ASMLite_-prefixed names to avoid self-referential backup loops.
    /// </summary>
    public static partial class ASMLiteBuilder
    {
        // ─── Constants ────────────────────────────────────────────────────────

        /// <summary>
        /// Name of the shared local Int parameter used to trigger slot actions.
        /// Encoding: Save=(slot-1)*3+1, Load=(slot-1)*3+2, Clear=(slot-1)*3+3.
        /// Value 0 = idle.
        /// </summary>
        internal const string CtrlParam = "ASMLite_Ctrl";

        internal const string DefaultRootControlName = "Settings Manager";
        internal const string DefaultPresetNameFormat = "Preset {slot}";
        internal const string DefaultSaveLabel = "Save";
        internal const string DefaultLoadLabel = "Load";
        internal const string DefaultClearPresetLabel = "Clear Preset";
        internal const string DefaultConfirmLabel = "Confirm";

        internal readonly struct CleanupReport
        {
            internal CleanupReport(int fxLayersRemoved, int fxParamsRemoved, int exprParamsRemoved, int menuControlsRemoved, bool descriptorMissing)
            {
                FxLayersRemoved = fxLayersRemoved;
                FxParamsRemoved = fxParamsRemoved;
                ExprParamsRemoved = exprParamsRemoved;
                MenuControlsRemoved = menuControlsRemoved;
                DescriptorMissing = descriptorMissing;
            }

            internal int FxLayersRemoved { get; }
            internal int FxParamsRemoved { get; }
            internal int ExprParamsRemoved { get; }
            internal int MenuControlsRemoved { get; }
            internal bool DescriptorMissing { get; }
        }

        internal readonly struct RebuildMigrationReport
        {
            internal RebuildMigrationReport(int staleVrcFuryRemoved, CleanupReport cleanup, bool componentMissing, bool avatarDescriptorFound)
            {
                StaleVrcFuryRemoved = staleVrcFuryRemoved;
                Cleanup = cleanup;
                ComponentMissing = componentMissing;
                AvatarDescriptorFound = avatarDescriptorFound;
            }

            internal int StaleVrcFuryRemoved { get; }
            internal CleanupReport Cleanup { get; }
            internal bool ComponentMissing { get; }
            internal bool AvatarDescriptorFound { get; }
        }

        internal readonly struct LegacyAliasContinuityReport
        {
            internal LegacyAliasContinuityReport(int mappedCount, int mirroredCount, int unmatchedCount, int malformedCount)
            {
                MappedCount = mappedCount;
                MirroredCount = mirroredCount;
                UnmatchedCount = unmatchedCount;
                MalformedCount = malformedCount;
            }

            internal int MappedCount { get; }
            internal int MirroredCount { get; }
            internal int UnmatchedCount { get; }
            internal int MalformedCount { get; }
        }

        internal readonly struct LegacyAliasBinding
        {
            internal LegacyAliasBinding(int slot, string sourceParamName, string legacyBackupName)
            {
                Slot = slot;
                SourceParamName = sourceParamName;
                LegacyBackupName = legacyBackupName;
            }

            internal int Slot { get; }
            internal string SourceParamName { get; }
            internal string LegacyBackupName { get; }
        }

        internal readonly struct BackupNamePlan
        {
            internal BackupNamePlan(List<VRCExpressionParameters.Parameter> backups, List<LegacyAliasBinding> legacyAliasBindings, LegacyAliasContinuityReport report)
            {
                Backups = backups;
                LegacyAliasBindings = legacyAliasBindings;
                Report = report;
            }

            internal List<VRCExpressionParameters.Parameter> Backups { get; }
            internal List<LegacyAliasBinding> LegacyAliasBindings { get; }
            internal LegacyAliasContinuityReport Report { get; }
        }

        internal readonly struct ParsedBackupName
        {
            internal ParsedBackupName(int slot, string sourceParamName)
            {
                Slot = slot;
                SourceParamName = sourceParamName;
            }

            internal int Slot { get; }
            internal string SourceParamName { get; }
        }

        internal readonly struct ParameterExclusionReport
        {
            internal ParameterExclusionReport(
                bool enabled,
                int rawRequestedCount,
                int requestedCount,
                int matchedCount,
                int ignoredSanitizationCount,
                int ignoredStaleCount,
                HashSet<string> canonicalExcludedNames)
            {
                Enabled = enabled;
                RawRequestedCount = rawRequestedCount;
                RequestedCount = requestedCount;
                MatchedCount = matchedCount;
                IgnoredSanitizationCount = ignoredSanitizationCount;
                IgnoredStaleCount = ignoredStaleCount;
                CanonicalExcludedNames = canonicalExcludedNames ?? new HashSet<string>(StringComparer.Ordinal);
            }

            internal bool Enabled { get; }
            internal int RawRequestedCount { get; }
            internal int RequestedCount { get; }
            internal int MatchedCount { get; }
            internal int IgnoredSanitizationCount { get; }
            internal int IgnoredStaleCount { get; }
            internal HashSet<string> CanonicalExcludedNames { get; }
            internal int IgnoredCount => IgnoredSanitizationCount + IgnoredStaleCount;
        }

        private static LegacyAliasContinuityReport s_latestLegacyAliasReport;
        private static ASMLiteBuildDiagnosticResult s_latestBuildDiagnostic = ASMLiteBuildDiagnosticResult.Pass();

        // ─── Public API ───────────────────────────────────────────────────────


        /// <summary>
        /// Entry point called during avatar build preprocessing.
        /// Reads the final avatar parameter schema and generates all slot assets.
        /// </summary>
        public static int Build(ASMLiteComponent component)
        {
            return BuildForLifecycle(component, null);
        }

        internal static int BuildForLifecycle(ASMLiteComponent component,
            Action<ASMLiteGeneratedAssetMirrorResult, ASMLiteFullControllerReferenceSnapshot> retainGeneratedGraph,
            bool deferRouting = false, string priorParameters = null)
        {
            var diagnostic = TryBuildWithDiagnostics(component, out int discoveredParamCount, retainGeneratedGraph, deferRouting, priorParameters);
            s_latestBuildDiagnostic = diagnostic;

            if (!diagnostic.Success)
            {
                Debug.LogError(diagnostic.Message);
                return -1;
            }

            return discoveredParamCount;
        }

        internal static ASMLiteBuildDiagnosticResult GetLatestBuildDiagnosticResult()
        {
            return s_latestBuildDiagnostic;
        }

        internal static ASMLiteBuildDiagnosticResult TryBuildWithDiagnostics(ASMLiteComponent component, out int discoveredParamCount,
            Action<ASMLiteGeneratedAssetMirrorResult, ASMLiteFullControllerReferenceSnapshot> retainGeneratedGraph = null,
            bool deferRouting = false, string priorParameters = null)
        {
            discoveredParamCount = -1;

            // Validate configuration even when the window slider is bypassed.
            string validationError = Validate(component);
            if (validationError != null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.ValidationFailed,
                    contextPath: "slotCount",
                    remediation: "Set slotCount to a value between 1 and 8 before building.",
                    message: validationError);
            }

            // 1. Find avatar descriptor
            var avDesc = component.GetComponentInParent<VRCAvatarDescriptor>();
            if (avDesc == null)
            {
                return ASMLiteBuildDiagnosticResult.Fail(
                    code: ASMLiteDiagnosticCodes.Build.ValidationFailed,
                    contextPath: "VRCAvatarDescriptor",
                    remediation: "Attach ASM-Lite under an avatar root that contains VRCAvatarDescriptor.",
                    message: $"[ASM-Lite] Build failed: no VRCAvatarDescriptor found in parent hierarchy of '{component.gameObject.name}'.");
            }

            string sourceDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(component);
            priorParameters ??= ASMLiteGeneratedAssetMirrorService.ResolvePriorParameters(component, sourceDir);
            var budgetDiagnostic = CalculateParameterBudget(avDesc,
                ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component), priorParameters).ToDiagnostic();
            if (!budgetDiagnostic.Success) return budgetDiagnostic;

            using var routing = deferRouting ? null : new RoutingTransaction(component);
            var capture = ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(component,
                "Build rollback baseline", out var previousReferences);
            ASMLiteBuildDiagnosticResult WiringFailure(ASMLiteBuildDiagnosticResult cause) => WrapCriticalBuildFailure(
                ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                $"[ASM-Lite] Build failed: could not ensure live VRCFury FullController asset wiring on '{component.gameObject.name}'.",
                "content", "Fix FullController wiring schema drift before build.", cause);
            if (!capture.Success && ASMLiteFullControllerWiring.HasLiveVrcFuryComponent(component))
                return WiringFailure(capture);

            ASMLiteBuildDiagnosticResult RestoreReferencesOnFailure(ASMLiteBuildDiagnosticResult failure)
            {
                if (!capture.Success)
                    return failure;
                var restored = ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(
                    component, previousReferences, "Build rollback wiring");
                return restored.Success ? failure : ASMLiteBuildDiagnosticResult.Fail(restored.Code,
                    restored.ContextPath, restored.Remediation, restored.Message, failure);
            }

            // Keep live VRCFury FullController asset wiring intact for preprocess/upload
            // paths where the editor window helpers are not involved. This auto-heals
            // stale prefab instances whose prms/parameters/globalParams references were
            // lost before VRCFury merges the generated menu.
            var fullControllerWiringResult = ASMLiteFullControllerWiring.TryWirePackageGeneratedAssetsWithDiagnostics(component, "Build");
            if (!fullControllerWiringResult.Success)
                return RestoreReferencesOnFailure(WiringFailure(fullControllerWiringResult));

            if (!capture.Success)
            {
                capture = ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(component,
                    "Build rollback baseline", out previousReferences);
                if (!capture.Success) return WiringFailure(capture);
            }

            // Keep live VRCFury FullController install-prefix wiring aligned with
            // current component settings for preprocess/upload paths where the
            // editor window helpers are not involved.
            var installPathSyncResult = deferRouting
                ? ASMLiteBuildDiagnosticResult.Pass()
                : TrySyncInstallPathRoutingWithDiagnostics(component, routing);
            if (!installPathSyncResult.Success)
            {
                return RestoreReferencesOnFailure(WrapCriticalBuildFailure(
                    buildCode: ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed,
                    message: $"[ASM-Lite] Build failed: could not sync live FullController install-prefix wiring on '{component.gameObject.name}'.",
                    contextPath: ASMLiteDriftProbe.MenuPrefixPath,
                    remediation: "Fix install-prefix wiring schema drift before build.",
                    innerDiagnostic: installPathSyncResult));
            }

            if (avDesc.expressionParameters == null)
            {
                Debug.LogWarning($"[ASM-Lite] No expressionParameters asset assigned on VRCAvatarDescriptor '{avDesc.gameObject.name}'. Generating empty layers.");
            }

            var history = LoadHistory(priorParameters);
            if (history == null)
                return ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.ParameterBudgetUnverifiable,
                    priorParameters, "Restore the avatar's expression parameters.", "[ASM-Lite] Backup history became unreadable.");
            var selection = PlanSelection(DiscoverSources(avDesc, GetFinalAvatarParams(avDesc)),
                ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component), history);
            var discoveredParams = selection.Sources;
            var exclusionReport = ResolveParameterExclusions(component, selection.Matched);

            if (!exclusionReport.Enabled)
            {
                Debug.Log("[ASM-Lite] Parameter exclusions: disabled (requested=0, matched=0, ignored=0).");
            }
            else
            {
                Debug.Log(
                    $"[ASM-Lite] Parameter exclusions: requested={exclusionReport.RequestedCount} (raw={exclusionReport.RawRequestedCount}), matched={exclusionReport.MatchedCount}, ignored={exclusionReport.IgnoredCount} (sanitized={exclusionReport.IgnoredSanitizationCount}, stale={exclusionReport.IgnoredStaleCount}).");
            }

#if ASM_LITE_VERBOSE
            Debug.Log($"[ASM-Lite] Discovered {discoveredParams.Count} custom parameters for '{component.gameObject.name}'.");
#endif

            // 4. Warn if zero params (layers will be generated with empty Copy lists)
            if (discoveredParams.Count == 0)
            {
                Debug.LogWarning($"[ASM-Lite] No custom parameters discovered. FX layers will be generated with empty driver lists.");
            }

            var legacyAliasPlan = selection.Storage;
            s_latestLegacyAliasReport = legacyAliasPlan.Report;

            Debug.Log(
                $"[ASM-Lite] Legacy backup continuity: mapped={legacyAliasPlan.Report.MappedCount}, mirrored={legacyAliasPlan.Report.MirroredCount}, unmatched={legacyAliasPlan.Report.UnmatchedCount}, malformed={legacyAliasPlan.Report.MalformedCount}.");

            // Populate only an avatar-owned staged graph. Retain its previous identities
            // until descriptor and live FullController references select the new graph.
            using var descriptorSnapshot = ASMLiteDirectDeliveryRollbackSnapshot.Capture(avDesc);
            var staged = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avDesc, sourceDir, stagedDir =>
            {
                string fxPath = ASMLiteAssetPaths.InGeneratedDirectory(stagedDir, ASMLiteAssetPaths.FXController);
                if (!TryRepairGeneratedFxControllerIfCorrupt(fxPath, "Build staged FX"))
                    throw new InvalidOperationException("Could not repair the avatar-owned staged FX controller.");
                PopulateFXController(AssetDatabase.LoadAssetAtPath<AnimatorController>(fxPath), discoveredParams, component.slotCount, legacyAliasPlan.LegacyAliasBindings);
                PopulateExpressionParams(AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(ASMLiteAssetPaths.InGeneratedDirectory(stagedDir, ASMLiteAssetPaths.ExprParams)), legacyAliasPlan);
                PopulateExpressionMenu(component, stagedDir);
            }, workingAssets: true);
            if (!staged.Success)
                return RestoreReferencesOnFailure(ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    staged.ContextPath, staged.Remediation, staged.Message));

            bool completed = false;
            ASMLiteBuildDiagnosticResult generationResult = ASMLiteBuildDiagnosticResult.Pass();
            try
            {
                // The old graph now lives in BackupPath; references moved with its GUIDs.
                string previousDir = string.IsNullOrEmpty(staged.BackupPath) ? sourceDir : staged.BackupPath;
                var descriptorRetarget = ASMLiteGeneratedAssetMirrorService.RetargetAvatarGeneratedAssets(avDesc,
                    previousDir, staged.TargetPath, ASMLiteGeneratedAssetMirrorOperation.RetargetAvatarToVendorized,
                    "[ASM-Lite] Could not select the avatar-owned generated graph.");
                // Legacy/mixed routing can still reference package templates after a working graph exists.
                if (descriptorRetarget.Success && previousDir != ASMLiteAssetPaths.GeneratedDir)
                    descriptorRetarget = ASMLiteGeneratedAssetMirrorService.RetargetAvatarGeneratedAssets(avDesc,
                        ASMLiteAssetPaths.GeneratedDir, staged.TargetPath, ASMLiteGeneratedAssetMirrorOperation.RetargetAvatarToVendorized,
                        "[ASM-Lite] Could not select the avatar-owned generated graph.");
                if (!descriptorRetarget.Success)
                    generationResult = ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                        descriptorRetarget.ContextPath, descriptorRetarget.Remediation, descriptorRetarget.Message);
                else
                    generationResult = ASMLiteFullControllerWiring.TryRetargetLiveFullControllerGeneratedAssetsWithDiagnostics(component, staged.TargetPath, "Build avatar-owned wiring");
                if (generationResult.Success)
                {
                    if (retainGeneratedGraph != null)
                    {
                        retainGeneratedGraph(staged, previousReferences);
                        completed = true;
                    }
                    else
                    {
                        var finalized = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(staged);
                        completed = finalized.Success;
                        if (!completed)
                            generationResult = ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                                finalized.ContextPath, finalized.Remediation, finalized.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                generationResult = ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                    staged.TargetPath, "Restore the retained avatar-owned graph before retrying.", ex.Message);
            }
            finally
            {
                if (!completed)
                {
                    var rollback = ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(staged);
                    if (!rollback.Success)
                        generationResult = ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                            staged.BackupPath, rollback.Remediation, rollback.Message, generationResult);
                    else if (!descriptorSnapshot.TryRestore(avDesc, out string context, out string remediation))
                        generationResult = ASMLiteBuildDiagnosticResult.Fail(ASMLiteDiagnosticCodes.Build.FullControllerWiringFailed,
                            context, remediation, "[ASM-Lite] Generated graph reference rollback failed.", generationResult);
                    var liveRestore = ASMLiteFullControllerWiring.TryRestoreLiveFullControllerReferenceSnapshot(component,
                        previousReferences, "Build rollback wiring");
                    if (!liveRestore.Success)
                        generationResult = ASMLiteBuildDiagnosticResult.Fail(liveRestore.Code, liveRestore.ContextPath,
                            liveRestore.Remediation, liveRestore.Message, generationResult);
                }
            }
            if (!generationResult.Success) return generationResult;

            // 9. Log completion
#if ASM_LITE_VERBOSE
            Debug.Log($"[ASM-Lite] Build complete for '{component.gameObject.name}': {component.slotCount} slots, {discoveredParams.Count} parameters backed up.");
#endif

            routing?.Commit();
            discoveredParamCount = discoveredParams.Count;
            return ASMLiteBuildDiagnosticResult.Pass();
        }

        // The SDK invokes the component's preprocess callback after VRCFury merges its
        // FullController. Reconcile only that disposable build output; never edit the
        // avatar's authored FX controller or expression-parameters asset.
        public static bool ReconcileAfterVrcFury(ASMLiteComponent component)
        {
            string validationError = Validate(component);
            if (validationError != null)
            {
                Debug.LogError(validationError);
                return false;
            }
            var avatar = component.GetComponentInParent<VRCAvatarDescriptor>();
            if (avatar == null)
            {
                Debug.LogError($"[ASM-Lite] Build failed: no VRCAvatarDescriptor found in parent hierarchy of '{component.gameObject.name}'.");
                return false;
            }

            AnimatorController bakedFx = null;
            foreach (var layer in avatar.baseAnimationLayers)
                if (layer.type == VRCAvatarDescriptor.AnimLayerType.FX)
                    bakedFx = layer.animatorController as AnimatorController;

            string bakedPath = AssetDatabase.GetAssetPath(bakedFx);
            if (bakedFx == null || !bakedPath.StartsWith("Packages/com.vrcfury.temp/Builds/", StringComparison.Ordinal))
            {
                Debug.LogError("[ASM-Lite] Late FX reconciliation refused: FX is not VRCFury-generated build output.");
                return false;
            }

            // Play Mode can preprocess the scene object itself. Unity restores the
            // original scene references on exit, but does not restore deleted asset GUIDs.
            // Plan from the merged schema without staging or publishing an authoring graph.
            var merged = avatar.expressionParameters?.parameters;
            if (merged == null) return false;
            string conflict = FindParameterSchemaConflict(merged);
            if (conflict != null)
            {
                Debug.LogError(new ASMLiteParameterBudget(merged.Length, 0, false, conflict).ToDiagnostic().ToLogString());
                return false;
            }
            var selection = PlanSelection(DiscoverSources(avatar, merged),
                ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component), merged);
            var selected = selection.Sources;
            var plan = selection.Storage;
            var generatedParams = CreateExpressionSchema(plan);

            var layers = bakedFx.layers;
            var drivers = new (VRC_AvatarParameterDriver save, VRC_AvatarParameterDriver load, VRC_AvatarParameterDriver reset)[component.slotCount];
            for (int slot = 1; slot <= component.slotCount; slot++)
            {
                string name = "ASMLite_Slot" + slot;
                AnimatorStateMachine machine = null;
                foreach (var layer in layers)
                {
                    if (layer.name != name && !layer.name.EndsWith("] " + name, StringComparison.Ordinal)) continue;
                    if (machine != null || layer.stateMachine == null) return false;
                    machine = layer.stateMachine;
                }

                if (machine == null)
                {
                    Debug.LogError("[ASM-Lite] Late FX reconciliation refused: generated slot layer was not merged.");
                    return false;
                }

                var states = machine.states;
                VRC_AvatarParameterDriver FindDriver(string stateName)
                {
                    AnimatorState state = null;
                    foreach (var child in states)
                    {
                        if (child.state == null || child.state.name != stateName) continue;
                        if (state != null) return null;
                        state = child.state;
                    }
                    return state == null ? null : Array.Find(state.behaviours,
                        behaviour => behaviour is VRC_AvatarParameterDriver) as VRC_AvatarParameterDriver;
                }

                var save = FindDriver("SaveSlot" + slot);
                var load = FindDriver("LoadSlot" + slot);
                var reset = FindDriver("ResetSlot" + slot);
                if (save == null || load == null || reset == null)
                {
                    Debug.LogError("[ASM-Lite] Late FX reconciliation refused: slot driver was not merged.");
                    return false;
                }
                drivers[slot - 1] = (save, load, reset);
            }

            var existingFx = new Dictionary<string, AnimatorControllerParameter>(StringComparer.Ordinal);
            foreach (var parameter in bakedFx.parameters)
                if (!existingFx.ContainsKey(parameter.name)) existingFx.Add(parameter.name, parameter);
            var existingExpr = new Dictionary<string, VRCExpressionParameters.Parameter>(StringComparer.Ordinal);
            foreach (var parameter in merged)
                if (!existingExpr.ContainsKey(parameter.name)) existingExpr.Add(parameter.name, parameter);

            if (existingFx.TryGetValue(CtrlParam, out var control) && control.type != AnimatorControllerParameterType.Int)
                return false;
            foreach (var parameter in generatedParams)
                if (existingExpr.TryGetValue(parameter.name, out var existing)
                    && existing.valueType != parameter.valueType)
                    return false;

            var expressionList = new List<VRCExpressionParameters.Parameter>(merged);
            int expressionAdded = 0;
            foreach (var parameter in generatedParams)
            {
                if (existingExpr.ContainsKey(parameter.name)) continue;
                expressionList.Add(parameter);
                existingExpr.Add(parameter.name, parameter);
                expressionAdded++;
            }
            var proposedParameters = expressionList.ToArray();
            var budget = MeasureParameterBudget(proposedParameters).ToDiagnostic();
            // Retain stale output entries. Do not reject a reducible intermediate array:
            // VRCFury deduplicates again during compression before the final callback.
            if (!budget.Success
                && proposedParameters.Select(p => p?.name).Distinct(StringComparer.Ordinal).Count() == proposedParameters.Length
                && CalculateParameterBudget(avatar,
                    ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component)).Complete)
            {
                Debug.LogError(budget.ToLogString());
                return false;
            }

            int fxAdded = 0;
            if (!existingFx.ContainsKey(CtrlParam))
            {
                bakedFx.AddParameter(CtrlParam, AnimatorControllerParameterType.Int);
                fxAdded++;
            }
            foreach (var parameter in selected)
            {
                if (!existingExpr.ContainsKey(parameter.name) || existingFx.ContainsKey(parameter.name)) continue;
                var added = new AnimatorControllerParameter { name = parameter.name, type = MapValueType(parameter.valueType) };
                bakedFx.AddParameter(added);
                existingFx.Add(added.name, added);
                fxAdded++;
            }

            var expressionCopy = UnityEngine.Object.Instantiate(avatar.expressionParameters);
            expressionCopy.parameters = proposedParameters;
            avatar.expressionParameters = expressionCopy;

            for (int i = 0; i < drivers.Length; i++)
            {
                var (save, load, reset) = drivers[i];
                PopulateSlotDrivers(i + 1, selected, plan.LegacyAliasBindings, save, load, reset);
                EditorUtility.SetDirty(save);
                EditorUtility.SetDirty(load);
                EditorUtility.SetDirty(reset);
            }
            EditorUtility.SetDirty(bakedFx);
            Debug.Log($"[ASM-Lite] Reconciled post-VRCFury FX: parameters={fxAdded}, expressionParameters={expressionAdded}, drivers={3 * drivers.Length}.");
            return true;
        }

        /// <summary>
        /// Validates the component configuration. Returns null if valid, or an error
        /// message string if invalid.
        /// </summary>
        public static string Validate(ASMLiteComponent component)
        {
            if (component == null)
                return "[ASM-Lite] component is null.";
            if (component.slotCount < 1 || component.slotCount > 8)
                return $"[ASM-Lite] slotCount must be between 1 and 8 (got {component.slotCount}).";
            return null;
        }

        internal static LegacyAliasContinuityReport GetLatestLegacyAliasContinuityReport()
        {
            return s_latestLegacyAliasReport;
        }

        private static ASMLiteBuildDiagnosticResult WrapCriticalBuildFailure(
            string buildCode,
            string message,
            string contextPath,
            string remediation,
            ASMLiteBuildDiagnosticResult innerDiagnostic)
        {
            if (!innerDiagnostic.Success && ASMLiteDiagnosticCodes.IsBuildCode(innerDiagnostic.Code))
                return innerDiagnostic;

            return ASMLiteBuildDiagnosticResult.Fail(
                code: buildCode,
                contextPath: contextPath,
                remediation: remediation,
                message: message,
                innerDiagnostic: innerDiagnostic.Success ? null : innerDiagnostic);
        }
        internal static bool TryRepairPackageGeneratedFxControllerIfCorrupt(string contextLabel)
        {
            return TryRepairGeneratedFxControllerIfCorrupt(ASMLiteAssetPaths.FXController, contextLabel);
        }

        private static bool TryRepairGeneratedFxControllerIfCorrupt(string controllerPath, string contextLabel)
        {
            string fullPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), controllerPath));
            if (!File.Exists(fullPath))
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: Generated FX controller file was not found at '{controllerPath}'.");
                return false;
            }

            string controllerText;
            try
            {
                controllerText = File.ReadAllText(fullPath);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: Failed to read generated FX controller at '{controllerPath}'. {ex.Message}");
                return false;
            }

            int danglingCount = CountDanglingLocalFileIds(controllerText);
            if (danglingCount == 0)
                return true;

            Debug.LogWarning($"[ASM-Lite] {contextLabel}: Detected {danglingCount} dangling local fileID reference(s) in generated FX controller. Clearing stale controller topology before rebuild.");

            if (!TryOverwriteCorruptedGeneratedFxControllerWithCleanTemplate(controllerPath, fullPath, contextLabel))
                return false;

            int remainingDanglingCount;
            try
            {
                remainingDanglingCount = CountDanglingLocalFileIds(File.ReadAllText(fullPath));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: FX controller topology was cleared, but the repaired asset could not be re-read from disk. {ex.Message}");
                return false;
            }

            if (remainingDanglingCount > 0)
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: Generated FX controller still contains {remainingDanglingCount} dangling local fileID reference(s) after attempted repair.");
                return false;
            }

            return true;
        }

        private static bool TryOverwriteCorruptedGeneratedFxControllerWithCleanTemplate(string controllerPath, string fullPath, string contextLabel)
        {
            string tempFolderPath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLite_FX_Repair_Temp");
            string tempFolderName = Path.GetFileName(tempFolderPath);
            AssetDatabase.CreateFolder("Assets", tempFolderName);

            string tempPath = tempFolderPath + "/" + Path.GetFileName(controllerPath);
            AnimatorController tempController = null;
            try
            {
                tempController = AnimatorController.CreateAnimatorControllerAtPath(tempPath);
                if (tempController == null)
                {
                    Debug.LogError($"[ASM-Lite] {contextLabel}: Failed to create a temporary AnimatorController repair template at '{tempPath}'.");
                    return false;
                }

                tempController.name = Path.GetFileNameWithoutExtension(controllerPath);
                EditorUtility.SetDirty(tempController);
                AssetDatabase.SaveAssets();

                string tempFullPath = Path.GetFullPath(tempPath);
                string cleanControllerText = File.ReadAllText(tempFullPath);
                cleanControllerText = NormalizeAnimatorControllerMainObjectName(
                    cleanControllerText,
                    Path.GetFileNameWithoutExtension(controllerPath));
                File.WriteAllText(fullPath, cleanControllerText);
                AssetDatabase.ImportAsset(controllerPath, ImportAssetOptions.ForceUpdate);

                var repairedController = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                if (repairedController == null)
                {
                    Debug.LogError($"[ASM-Lite] {contextLabel}: Generated FX controller could not be reloaded after writing a clean repair template.");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ASM-Lite] {contextLabel}: Failed to overwrite the corrupted generated FX controller with a clean repair template. {ex.Message}");
                return false;
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempFolderPath);
            }
        }

        internal static int CountDanglingLocalFileIds(string controllerText)
        {
            if (string.IsNullOrEmpty(controllerText))
                return 0;

            controllerText = controllerText.Replace(((char)13).ToString(), string.Empty);

            var definedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(controllerText, @"^--- !u!\d+ &(-?\d+)$", RegexOptions.Multiline))
            {
                if (match.Success)
                    definedIds.Add(match.Groups[1].Value);
            }

            int danglingCount = 0;
            foreach (Match match in Regex.Matches(controllerText, @"\{fileID: (-?\d+)\}"))
            {
                if (!match.Success)
                    continue;

                string fileId = match.Groups[1].Value;
                if (fileId == "0" || fileId == "9100000")
                    continue;
                if (definedIds.Contains(fileId))
                    continue;

                danglingCount++;
            }

            return danglingCount;
        }

        private static string NormalizeAnimatorControllerMainObjectName(string controllerText, string expectedName)
        {
            if (string.IsNullOrEmpty(controllerText) || string.IsNullOrEmpty(expectedName))
                return controllerText;

            return Regex.Replace(
                controllerText,
                @"(--- !u!91 &9100000\s+AnimatorController:\s+[\s\S]*?  m_Name: )([^\r\n]*)",
                match => match.Groups[1].Value + expectedName,
                RegexOptions.Multiline);
        }

        private static void ClearGeneratedFxControllerTopology(AnimatorController ctrl)
        {
            if (ctrl == null)
                return;

            for (int i = ctrl.layers.Length - 1; i >= 0; i--)
                ctrl.RemoveLayer(i);

            RemoveControllerSubAssets(ctrl);

            while (ctrl.parameters.Length > 0)
                ctrl.RemoveParameter(ctrl.parameters[0]);
        }


        // ─── Migration ────────────────────────────────────────────────────────

        /// <summary>
        /// Collapses duplicate stale VRCFury (VF.Model.VRCFury) components on an
        /// ASM-Lite prefab instance while preserving one component for the active
        /// FullController delivery path.
        ///
        /// This migration helper exists for upgrading older prefab instances whose
        /// serialized VF payload may contain duplicate VRCFury components. It is safe
        /// to call multiple times.
        /// </summary>
        public static void MigrateStaleVRCFuryComponents(ASMLiteComponent component)
        {
            _ = MigrateStaleVRCFuryComponentsWithReport(component);
        }

        internal static int MigrateStaleVRCFuryComponentsWithReport(ASMLiteComponent component)
        {
            return ASMLiteMigrationContinuityService.MigrateStaleVRCFuryComponentsWithReport(component);
        }

        internal static RebuildMigrationReport PrepareRevertedDeliveryRebuild(ASMLiteComponent component)
        {
            return ASMLiteMigrationContinuityService.PrepareRevertedDeliveryRebuild(component);
        }

        internal static bool TryDetachToDirectDelivery(ASMLiteComponent component, out string detail,
            ASMLiteDirectDeliveryRollbackSnapshot rollback = null)
        {
            detail = string.Empty;

            string validationError = Validate(component);
            if (validationError != null)
            {
                detail = validationError;
                return false;
            }

            var avDesc = component.GetComponentInParent<VRCAvatarDescriptor>();
            if (avDesc == null)
            {
                detail = $"[ASM-Lite] Detach failed: no VRCAvatarDescriptor found in parent hierarchy of '{component.gameObject.name}'.";
                return false;
            }

            if (!TryPreflightDirectDelivery(avDesc, out detail))
                return false;

            string generatedDir = component.useVendorizedGeneratedAssets
                ? component.vendorizedGeneratedAssetsPath : ASMLiteAssetPaths.ResolveGeneratedDirectory(component);
            if (generatedDir == ASMLiteAssetPaths.GeneratedDir)
            {
                if (BuildForLifecycle(component, null, deferRouting: true) < 0)
                {
                    detail = GetLatestBuildDiagnosticResult().ToLogString();
                    return false;
                }
                generatedDir = ASMLiteAssetPaths.ResolveGeneratedDirectory(component);
            }
            var history = LoadHistory(ASMLiteAssetPaths.InGeneratedDirectory(generatedDir, ASMLiteAssetPaths.ExprParams));
            if (history == null)
            {
                detail = "[ASM-Lite] Detach failed: restore the avatar's generated backup history before retrying.";
                return false;
            }
            var selection = DirectSelection(component, avDesc, history);
            var retarget = ASMLiteGeneratedAssetMirrorService.RetargetAvatarGeneratedAssetsToVendorized(avDesc, generatedDir);
            if (!retarget.Success)
            {
                detail = retarget.ToLogString();
                return false;
            }
            PopulateExpressionMenu(component, generatedDir, rollback);
            if (!InjectExpressionMenu(avDesc, component, out detail)
                || !InjectFXLayers(avDesc, selection, component.slotCount, generatedDir, out detail))
                return false;
            InjectExpressionParams(avDesc.expressionParameters, selection.Storage);

            EditorUtility.SetDirty(avDesc);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            detail = $"Detached to direct delivery on '{avDesc.gameObject.name}' with {selection.Sources.Count} discovered parameter(s).";
            return true;
        }

        /// <summary>
        /// Removes all ASM-Lite injected content from the avatar's FX controller,
        /// expression parameters, and expression menu. Called when removing the
        /// ASM-Lite prefab from the avatar.
        /// </summary>
        public static void CleanUpAvatarAssets(VRCAvatarDescriptor avDesc)
        {
            _ = CleanUpAvatarAssetsWithReport(avDesc);
        }

        internal static CleanupReport CleanUpAvatarAssetsWithReport(VRCAvatarDescriptor avDesc)
        {
            return ASMLiteMigrationContinuityService.CleanUpAvatarAssetsWithReport(avDesc);
        }
    }
}
