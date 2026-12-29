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
        /// <summary>
        /// Clears and regenerates all parameters and layers in the managed FX
        /// AnimatorController, then marks the asset dirty for the consolidated
        /// SaveAssets call in Build().
        ///
        /// Generates control, live-source, and default parameters in the managed FX controller.
        /// Backup storage remains in the expression parameter asset, not the FX parameter table.
        /// Uses one shared local control Int (ASMLite_Ctrl) for all slot actions.
        /// </summary>
        private static void PopulateFXController(
            AnimatorController ctrl,
            List<VRCExpressionParameters.Parameter> avatarParams,
            int slotCount,
            List<LegacyAliasBinding> legacyAliasBindings)
        {
            if (ctrl == null)
            {
                throw new InvalidOperationException("[ASM-Lite] Avatar-owned FX controller is missing.");
            }

            string expectedControllerName = Path.GetFileNameWithoutExtension(ASMLiteAssetPaths.FXController);
            if (!string.Equals(ctrl.name, expectedControllerName, StringComparison.Ordinal))
                ctrl.name = expectedControllerName;

            ClearGeneratedFxControllerTopology(ctrl);

            // Add one shared control parameter for all slots.
            ctrl.AddParameter(CtrlParam, AnimatorControllerParameterType.Int);

            // Pre-compute mapped parameter types to avoid repeated MapValueType calls
            var mappedTypes = new AnimatorControllerParameterType[avatarParams.Count];
            for (int i = 0; i < avatarParams.Count; i++)
                mappedTypes[i] = MapValueType(avatarParams[i].valueType);

            // Declare live sources for VRCFury's FullController globalParams=["*"] binding.
            // Backup-only storage is already declared in the expression schema; duplicating
            // it in FX makes the controller parameter table grow with every active slot.
            // Track names added to guard against duplicate avatar param names.
            var addedParams = new HashSet<string>();
            for (int i = 0; i < avatarParams.Count; i++)
            {
                var p = avatarParams[i];
                if (addedParams.Add(p.name))
                    ctrl.AddParameter(p.name, mappedTypes[i]);
                else
                    Debug.LogWarning($"[ASM-Lite] Duplicate discovered parameter skipped: '{p.name}'");
            }


            // Generate one layer per slot.
            for (int slot = 1; slot <= slotCount; slot++)
                AddSlotLayer(ctrl, slot, avatarParams, legacyAliasBindings);

            EditorUtility.SetDirty(ctrl);
            // SaveAssets is called once in Build() after all three Populate methods complete.
        }

        private static void RemoveControllerSubAssets(AnimatorController ctrl)
        {
            if (ctrl == null)
                return;

            string controllerPath = AssetDatabase.GetAssetPath(ctrl);
            if (string.IsNullOrWhiteSpace(controllerPath))
                return;

            var subAssets = AssetDatabase.LoadAllAssetsAtPath(controllerPath);
            for (int i = 0; i < subAssets.Length; i++)
            {
                var subAsset = subAssets[i];
                if (subAsset == null || subAsset == ctrl)
                    continue;
                if (!AssetDatabase.IsSubAsset(subAsset))
                    continue;

                UnityEngine.Object.DestroyImmediate(subAsset, true);
            }
        }

        /// <summary>
        /// Builds one FX animator layer for the given slot with Idle, SaveSlot,
        /// LoadSlot, and ResetSlot states, each backed by a VRCAvatarParameterDriver.
        /// ResetSlot restores the slot's backup parameters to defaults and also
        /// applies those defaults back onto the live avatar parameters.
        ///
        /// Uses a single shared control Int (ASMLite_Ctrl) with encoded values:
        /// Save=(slot-1)*3+1, Load=(slot-1)*3+2, Clear=(slot-1)*3+3.
        /// </summary>
        private static void AddSlotLayer(
            AnimatorController ctrl,
            int slot,
            List<VRCExpressionParameters.Parameter> avatarParams,
            List<LegacyAliasBinding> legacyAliasBindings)
        {
            string slotName = $"ASMLite_Slot{slot}";

            // Control encoding for this slot (shared Int trigger param)
            int saveValue  = (slot - 1) * 3 + 1;
            int loadValue  = (slot - 1) * 3 + 2;
            int clearValue = (slot - 1) * 3 + 3;

            // Create and register the state machine as a sub-asset of the controller so
            // it survives serialization (required when HideInHierarchy is set).
            var sm = new AnimatorStateMachine
            {
                name      = slotName,
                hideFlags = HideFlags.HideInHierarchy
            };
            AssetDatabase.AddObjectToAsset(sm, ctrl);

            var layer = new AnimatorControllerLayer
            {
                name          = slotName,
                defaultWeight = 1f,
                stateMachine  = sm
            };
            ctrl.AddLayer(layer);

            // IMPORTANT: AddLayer copies the struct, so we must re-fetch the live
            // stateMachine reference from the controller after adding.
            int layerIndex = ctrl.layers.Length - 1;
            sm = ctrl.layers[layerIndex].stateMachine;

            // ── Create states ────────────────────────────────────────────────

            var idleState = sm.AddState("Idle", new Vector3(250, 0, 0));
            idleState.writeDefaultValues = false;

            var saveState = sm.AddState($"SaveSlot{slot}", new Vector3(500, -75, 0));
            saveState.writeDefaultValues = false;

            var loadState = sm.AddState($"LoadSlot{slot}", new Vector3(500, 0, 0));
            loadState.writeDefaultValues = false;

            var resetState = sm.AddState($"ResetSlot{slot}", new Vector3(500, 75, 0));
            resetState.writeDefaultValues = false;

            sm.defaultState = idleState;

            // ── Save state: avatar param → backup param, then reset control ──

            var saveDriver  = saveState.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            var loadDriver  = loadState.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            var resetDriver = resetState.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            PopulateSlotDrivers(slot, avatarParams, legacyAliasBindings, saveDriver, loadDriver, resetDriver);

            AddConditionTransition(idleState, saveState,  CtrlParam, AnimatorConditionMode.Equals, saveValue);
            AddConditionTransition(idleState, loadState,  CtrlParam, AnimatorConditionMode.Equals, loadValue);
            AddConditionTransition(idleState, resetState, CtrlParam, AnimatorConditionMode.Equals, clearValue);
            AddExitTimeTransition(saveState,  idleState);
            AddExitTimeTransition(loadState,  idleState);
            AddExitTimeTransition(resetState, idleState);
        }

        private static void PopulateSlotDrivers(int slot, List<VRCExpressionParameters.Parameter> avatarParams,
            List<LegacyAliasBinding> legacyAliasBindings, VRC_AvatarParameterDriver saveDriver,
            VRC_AvatarParameterDriver loadDriver, VRC_AvatarParameterDriver resetDriver)
        {
            var operations = PlanSlotDrivers(slot, avatarParams, legacyAliasBindings);
            saveDriver.parameters = operations.save;
            loadDriver.parameters = operations.load;
            resetDriver.parameters = operations.reset;
            saveDriver.localOnly = loadDriver.localOnly = resetDriver.localOnly = true;
        }

        private static (List<VRC_AvatarParameterDriver.Parameter> save, List<VRC_AvatarParameterDriver.Parameter> load,
            List<VRC_AvatarParameterDriver.Parameter> reset) PlanSlotDrivers(int slot,
            List<VRCExpressionParameters.Parameter> avatarParams, List<LegacyAliasBinding> legacyAliasBindings)
        {
            // Pre-size all three lists and build in a single pass to avoid 3x iteration.
            int slotAliasCount = CountLegacyAliasBindingsForSlot(slot, legacyAliasBindings);
            var saveParams  = new List<VRC_AvatarParameterDriver.Parameter>(avatarParams.Count + slotAliasCount + 3);
            var loadParams  = new List<VRC_AvatarParameterDriver.Parameter>(avatarParams.Count + slotAliasCount + 3);
            var resetParams = new List<VRC_AvatarParameterDriver.Parameter>(avatarParams.Count + slotAliasCount + 3);

            var seenDriverParams = new HashSet<string>(StringComparer.Ordinal);
            var seenSavePairs = new HashSet<string>(StringComparer.Ordinal);
            var seenLoadPairs = new HashSet<string>(StringComparer.Ordinal);
            var seenResetDestinations = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < avatarParams.Count; i++)
            {
                var p = avatarParams[i];
                if (p == null || string.IsNullOrWhiteSpace(p.name))
                    continue;

                // Guard against duplicate-discovered parameter names. Duplicate names
                // can cause VRCAvatarParameterDriver parameter assignment to throw.
                if (!seenDriverParams.Add(p.name))
                {
                    Debug.LogWarning($"[ASM-Lite] Duplicate discovered parameter skipped in slot driver: '{p.name}'");
                    continue;
                }

                string deterministicBackupName = $"ASMLite_Bak_S{slot}_{p.name}";

                bool isBoolParameter = p.valueType == VRCExpressionParameters.ValueType.Bool;
                // Match the typed defaults seeded on the controller, not runtime default parameters.
                float configuredDefault = isBoolParameter ? (p.defaultValue != 0f ? 1f : 0f)
                    : p.valueType == VRCExpressionParameters.ValueType.Int ? (int)p.defaultValue : p.defaultValue;
                AddDriverCopy(saveParams, seenSavePairs, p.name, deterministicBackupName);
                AddDriverCopy(loadParams, seenLoadPairs, deterministicBackupName, p.name);
                // Clear the slot's backup param to default so a subsequent
                // Load on this slot returns defaults instead of stale saved values.
                // Also apply defaults back to the live avatar parameter immediately
                // so Clear Preset visibly resets the avatar instead of requiring an
                // extra Load action afterward.
                AddDriverReset(resetParams, seenResetDestinations, deterministicBackupName, configuredDefault);
                AddDriverReset(resetParams, seenResetDestinations, p.name, configuredDefault);

                AddLegacyAliasDriverCopiesForSlot(
                    slot,
                    p.name,
                    configuredDefault,
                    legacyAliasBindings,
                    saveParams,
                    seenSavePairs,
                    loadParams,
                    seenLoadPairs,
                    resetParams,
                    seenResetDestinations);
            }

            // Zone B: trailing Set entries reset shared control Int back to idle (0)
            var resetCtrlEntry = new VRC_AvatarParameterDriver.Parameter
            {
                type  = VRC_AvatarParameterDriver.ChangeType.Set,
                name  = CtrlParam,
                value = 0f,
            };
            saveParams.Add(resetCtrlEntry);
            loadParams.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type  = VRC_AvatarParameterDriver.ChangeType.Set,
                name  = CtrlParam,
                value = 0f,
            });
            resetParams.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type  = VRC_AvatarParameterDriver.ChangeType.Set,
                name  = CtrlParam,
                value = 0f,
            });
            return (saveParams, loadParams, resetParams);
        }

        private static int CountLegacyAliasBindingsForSlot(int slot, List<LegacyAliasBinding> bindings)
        {
            if (bindings == null || bindings.Count == 0)
                return 0;

            int count = 0;
            for (int i = 0; i < bindings.Count; i++)
            {
                if (bindings[i].Slot == slot)
                    count++;
            }

            return count;
        }

        private static void AddLegacyAliasDriverCopiesForSlot(
            int slot,
            string sourceParamName,
            float configuredDefault,
            List<LegacyAliasBinding> bindings,
            List<VRC_AvatarParameterDriver.Parameter> saveParams,
            HashSet<string> seenSavePairs,
            List<VRC_AvatarParameterDriver.Parameter> loadParams,
            HashSet<string> seenLoadPairs,
            List<VRC_AvatarParameterDriver.Parameter> resetParams,
            HashSet<string> seenResetDestinations)
        {
            if (bindings == null || bindings.Count == 0)
                return;

            for (int i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (binding.Slot != slot)
                    continue;
                if (!string.Equals(binding.SourceParamName, sourceParamName, StringComparison.Ordinal))
                    continue;
                if (string.IsNullOrWhiteSpace(binding.LegacyBackupName))
                    continue;

                AddDriverCopy(saveParams, seenSavePairs, sourceParamName, binding.LegacyBackupName);
                AddDriverCopy(loadParams, seenLoadPairs, binding.LegacyBackupName, sourceParamName);
                AddDriverReset(resetParams, seenResetDestinations, binding.LegacyBackupName, configuredDefault);
                AddDriverReset(resetParams, seenResetDestinations, sourceParamName, configuredDefault);
            }
        }

        private static void AddDriverReset(
            List<VRC_AvatarParameterDriver.Parameter> target,
            HashSet<string> seenDestinations,
            string destination,
            float configuredDefault)
        {
            if (string.IsNullOrWhiteSpace(destination) || !seenDestinations.Add(destination))
                return;

            target.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Set,
                name = destination,
                value = configuredDefault,
            });
        }

        private static void AddDriverCopy(
            List<VRC_AvatarParameterDriver.Parameter> target,
            HashSet<string> seenPairs,
            string source,
            string destination)
        {
            if (target == null || seenPairs == null)
                return;
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(destination))
                return;

            string key = source + "\u001F" + destination;
            if (!seenPairs.Add(key))
                return;

            target.Add(new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Copy,
                source = source,
                name = destination,
            });
        }

        /// <summary>
        /// Maps a VRCExpressionParameters ValueType to the corresponding
        /// AnimatorControllerParameterType. Uses ValueType (not ParameterType) --
        /// the enum is on VRCExpressionParameters, not on the parameter struct.
        /// </summary>
        internal static AnimatorControllerParameterType MapValueType(VRCExpressionParameters.ValueType vt)
        {
            switch (vt)
            {
                case VRCExpressionParameters.ValueType.Int:   return AnimatorControllerParameterType.Int;
                case VRCExpressionParameters.ValueType.Float: return AnimatorControllerParameterType.Float;
                case VRCExpressionParameters.ValueType.Bool:  return AnimatorControllerParameterType.Bool;
                default:
                    Debug.LogWarning($"[ASM-Lite] Unknown VRCExpressionParameters.ValueType '{vt}'. Defaulting to Float.");
                    return AnimatorControllerParameterType.Float;
            }
        }

        /// <summary>
        /// Adds an immediate condition-based transition between two animator states.
        /// hasExitTime = false, duration = 0.
        /// </summary>
        private static void AddConditionTransition(
            AnimatorState from, AnimatorState to,
            string param, AnimatorConditionMode mode, int threshold)
        {
            var t = from.AddTransition(to);
            t.hasExitTime    = false;
            t.exitTime       = 0f;
            t.duration       = 0f;
            t.hasFixedDuration = true;
            t.AddCondition(mode, threshold, param);
        }

        /// <summary>
        /// Adds an exit-time transition with exitTime = 0 (immediate after one frame).
        /// Used for action → Idle returns.
        /// </summary>
        private static void AddExitTimeTransition(AnimatorState from, AnimatorState to)
        {
            var t = from.AddTransition(to);
            t.hasExitTime    = true;
            t.exitTime       = 0f;
            t.duration       = 0f;
            t.hasFixedDuration = true;
        }
    }
}
