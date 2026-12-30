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
    public static partial class ASMLiteBuilder
    {
        internal static bool TryPreflightDirectDelivery(VRCAvatarDescriptor avatar, out string detail)
        {
            detail = string.Empty;
            if (avatar?.expressionsMenu == null)
                detail = "[ASM-Lite] Detach failed: no expressionsMenu on avatar descriptor.";
            else if (avatar.expressionParameters == null)
                detail = "[ASM-Lite] Detach failed: no expressionParameters on avatar descriptor.";
            else if (avatar.baseAnimationLayers == null
                || !avatar.baseAnimationLayers.Any(layer => layer.type == VRCAvatarDescriptor.AnimLayerType.FX))
                detail = "[ASM-Lite] Detach failed: no FX layer on avatar descriptor.";
            else if (avatar.baseAnimationLayers.Any(layer => layer.type == VRCAvatarDescriptor.AnimLayerType.FX
                && !layer.isDefault && layer.animatorController != null && !(layer.animatorController is AnimatorController)))
                detail = "[ASM-Lite] Detach requires an editable AnimatorController for custom FX. The existing controller was not replaced.";
            else if ((avatar.expressionsMenu.controls?.Count(control =>
                !ASMLiteGeneratedOwnershipPolicy.IsGeneratedRootMenuControl(control, avatar)) ?? 0) >= 8)
                detail = "[ASM-Lite] Detach failed: avatar expression menu already has 8 unrelated controls.";
            return string.IsNullOrEmpty(detail);
        }

        /// <summary>
        /// Injects ASM-Lite FX layers and parameters directly into the avatar's
        /// FX AnimatorController. Removes any previously injected ASMLite_ layers
        /// and parameters first (idempotent). If the avatar has no custom FX
        /// controller, the stub controller is assigned directly.
        /// </summary>
        private static bool InjectFXLayers(VRCAvatarDescriptor avDesc, SelectionPlan plan, int slotCount, string generatedDir, out string detail)
        {
            detail = string.Empty;
            // Find the FX layer in baseAnimationLayers (type == FX)
            int fxIndex = -1;
            for (int i = 0; i < avDesc.baseAnimationLayers.Length; i++)
            {
                if (avDesc.baseAnimationLayers[i].type == VRCAvatarDescriptor.AnimLayerType.FX)
                {
                    fxIndex = i;
                    break;
                }
            }

            if (fxIndex < 0)
            {
                detail = "[ASM-Lite] No FX layer found in avatar descriptor. Cannot inject FX layers.";
                return false;
            }

            var fxLayer = avDesc.baseAnimationLayers[fxIndex];
            var ctrl = fxLayer.animatorController as AnimatorController;
            var generated = AssetDatabase.LoadAssetAtPath<AnimatorController>(
                ASMLiteAssetPaths.InGeneratedDirectory(generatedDir, ASMLiteAssetPaths.FXController));
            if (ctrl == null || fxLayer.isDefault || ctrl == generated)
            {
                if (generated == null || !MatchesSlotPlan(generated, plan, slotCount))
                {
                    detail = "[ASM-Lite] Generated FX does not match the current settings. Rebuild before detaching.";
                    return false;
                }
                fxLayer.isDefault = false;
                fxLayer.isEnabled = true;
                fxLayer.animatorController = generated;
                avDesc.baseAnimationLayers[fxIndex] = fxLayer;
                return true;
            }

            var retained = ctrl.parameters.Where(p => !ASMLiteGeneratedOwnershipPolicy.IsGeneratedFxParameter(p)).ToArray();
            var types = new Dictionary<string, AnimatorControllerParameterType>(StringComparer.Ordinal);
            foreach (var p in retained)
                if (!types.TryAdd(p.name, p.type) && types[p.name] != p.type)
                {
                    detail = $"[ASM-Lite] Conflicting FX types for '{p.name}'.";
                    return false;
                }
            foreach (var source in plan.Sources)
                if (types.TryGetValue(source.name, out var existing) && existing != MapValueType(source.valueType))
                {
                    detail = $"[ASM-Lite] FX type conflicts with the selected parameter '{source.name}'.";
                    return false;
                }
            ASMLiteMigrationContinuityService.UnlinkGeneratedFxLayers(ctrl);
            ctrl.parameters = retained;
            ctrl.AddParameter(CtrlParam, AnimatorControllerParameterType.Int);
            foreach (var source in plan.Sources)
                if (!types.ContainsKey(source.name)) ctrl.AddParameter(source.name, MapValueType(source.valueType));
            for (int slot = 1; slot <= slotCount; slot++)
                AddSlotLayer(ctrl, slot, plan.Sources, plan.Storage.LegacyAliasBindings);
            EditorUtility.SetDirty(ctrl);
            return true;
        }

        private static void InjectExpressionParams(VRCExpressionParameters parameters, BackupNamePlan plan)
        {
            var authored = parameters.parameters ?? Array.Empty<VRCExpressionParameters.Parameter>();
            parameters.parameters = authored.Where(p => !ASMLiteGeneratedOwnershipPolicy.IsGeneratedExpressionParameter(p))
                .Concat(CreateExpressionSchema(plan)).ToArray();
            EditorUtility.SetDirty(parameters);
        }

        /// <summary>
        /// Injects the ASM-Lite root submenu entry directly into the avatar's
        /// VRCExpressionsMenu. Removes any previously injected entry first
        /// (idempotent). The submenu references the generated presets menu asset.
        /// </summary>
        private static bool InjectExpressionMenu(VRCAvatarDescriptor avDesc, ASMLiteComponent component, out string detail)
        {
            detail = string.Empty;
            var rootMenu = avDesc.expressionsMenu;
            if (rootMenu == null)
            {
                detail = "[ASM-Lite] InjectExpressionMenu: no expressionsMenu on avatar descriptor.";
                return false;
            }

            if (rootMenu.controls == null)
                rootMenu.controls = new List<VRCExpressionsMenu.Control>();

            // Load the generated presets menu that PopulateExpressionMenu created.
            string generatedDir = component.useVendorizedGeneratedAssets ? component.vendorizedGeneratedAssetsPath : ASMLiteAssetPaths.ResolveGeneratedDirectory(component);
            string presetsMenuPath = generatedDir + "/" + ASMLiteGeneratedOwnershipPolicy.PresetsMenuFileName;
            var presetsMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(presetsMenuPath);
            if (presetsMenu == null)
            {
                detail = $"[ASM-Lite] InjectExpressionMenu: presets menu not found at '{presetsMenuPath}'. Was PopulateExpressionMenu called first?";
                return false;
            }

            string effectiveRootControlName = ResolveEffectiveRootControlName(component);

            // Labels do not establish ownership. Check capacity before removing proven generated entries.
            if (rootMenu.controls.Count(c => !ASMLiteGeneratedOwnershipPolicy.IsGeneratedRootMenuControl(c, avDesc)) >= 8)
            {
                detail = $"[ASM-Lite] InjectExpressionMenu: avatar expression menu already has 8 controls. Cannot add {effectiveRootControlName} entry.";
                return false;
            }
            rootMenu.controls.RemoveAll(c => ASMLiteGeneratedOwnershipPolicy.IsGeneratedRootMenuControl(c, avDesc));

            var iconPresets = AssetDatabase.LoadAssetAtPath<Texture2D>(ASMLiteAssetPaths.IconPresets);
            Texture2D effectiveRootControlIcon = ResolveEffectiveRootControlIcon(component, iconPresets);

            rootMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name    = effectiveRootControlName,
                type    = VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = presetsMenu,
                icon    = effectiveRootControlIcon,
            });

            EditorUtility.SetDirty(rootMenu);

#if ASM_LITE_VERBOSE
            Debug.Log($"[ASM-Lite] InjectExpressionMenu: '{effectiveRootControlName}' entry added to avatar expression menu.");
#endif
            return true;
        }

        private static SelectionPlan DirectSelection(ASMLiteComponent component, VRCAvatarDescriptor avatar,
            VRCExpressionParameters.Parameter[] history) => PlanSelection(
                DiscoverSources(avatar, avatar.expressionParameters.parameters),
                ASMLiteMigrationContinuityService.CaptureCustomizationSnapshot(component), history);

        // Backup cells exist only in the expression schema. Checking FX declarations alone
        // would accept every missing cell. Check the ordered writes, including legacy aliases.
        internal static bool VerifyDirectParameters(ASMLiteComponent component, VRCAvatarDescriptor avatar,
            AnimatorController fx, string generatedDir)
        {
            if (!component || !fx || avatar.expressionParameters?.parameters == null) return false;
            var history = LoadHistory(ASMLiteAssetPaths.InGeneratedDirectory(generatedDir, ASMLiteAssetPaths.ExprParams));
            if (history == null) return false;
            var plan = DirectSelection(component, avatar, history);
            var actual = new Dictionary<string, VRCExpressionParameters.Parameter>(StringComparer.Ordinal);
            foreach (var row in avatar.expressionParameters.parameters)
                if (ASMLiteGeneratedOwnershipPolicy.IsGeneratedExpressionParameter(row) && !actual.TryAdd(row.name, row)) return false;
            var expected = CreateExpressionSchema(plan.Storage);
            if (actual.Count != expected.Length) return false;
            foreach (var row in expected)
                if (!actual.TryGetValue(row.name, out var entry) || row.valueType != entry.valueType
                    || row.saved != entry.saved || row.networkSynced != entry.networkSynced
                    || entry.defaultValue != row.defaultValue) return false;
            return MatchesSlotPlan(fx, plan, component.slotCount);
        }

        private static bool MatchesSlotPlan(AnimatorController fx, SelectionPlan plan, int slotCount)
        {
            var bindings = new Dictionary<string, AnimatorControllerParameterType>(StringComparer.Ordinal);
            foreach (var p in fx.parameters)
                if (!bindings.TryAdd(p.name, p.type) && bindings[p.name] != p.type) return false;
            if (!bindings.TryGetValue(CtrlParam, out var ctrl) || ctrl != AnimatorControllerParameterType.Int) return false;
            foreach (var p in plan.Sources)
                if (!bindings.TryGetValue(p.name, out var type) || type != MapValueType(p.valueType)) return false;
            var layers = fx.layers;
            if (layers.Count(layer => layer.name.StartsWith("ASMLite_Slot", StringComparison.Ordinal)) != slotCount) return false;
            for (int slot = 1; slot <= slotCount; slot++)
            {
                var machine = Array.Find(layers, layer => layer.name == $"ASMLite_Slot{slot}")?.stateMachine;
                if (machine == null || machine.defaultState?.name != "Idle") return false;
                var states = machine.states;
                var ops = PlanSlotDrivers(slot, plan.Sources, plan.Storage.LegacyAliasBindings);
                if (!MatchesDriver(states, "SaveSlot" + slot, ops.save)
                    || !MatchesDriver(states, "LoadSlot" + slot, ops.load)
                    || !MatchesDriver(states, "ResetSlot" + slot, ops.reset)) return false;
            }
            return true;
        }

        private static bool MatchesDriver(ChildAnimatorState[] states, string name, List<VRC_AvatarParameterDriver.Parameter> expected)
        {
            VRC_AvatarParameterDriver driver = null;
            foreach (var child in states)
            {
                if (child.state == null || child.state.name != name) continue;
                var behaviours = child.state.behaviours;
                if (driver != null || behaviours.Length != 1 || !(behaviours[0] is VRC_AvatarParameterDriver found)) return false;
                driver = found;
            }
            if (driver == null || !driver.localOnly || driver.parameters?.Count != expected.Count) return false;
            for (int i = 0; i < expected.Count; i++)
            {
                var operation = driver.parameters[i];
                var wanted = expected[i];
                if (operation == null || operation.name != wanted.name || operation.type != wanted.type
                    || (wanted.type == VRC_AvatarParameterDriver.ChangeType.Copy
                        ? operation.source != wanted.source || operation.convertRange : operation.value != wanted.value)) return false;
            }
            return true;
        }
    }
}
