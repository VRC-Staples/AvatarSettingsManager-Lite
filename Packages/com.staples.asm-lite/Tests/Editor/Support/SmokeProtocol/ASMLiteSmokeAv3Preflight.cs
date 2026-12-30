using System;
using System.Collections.Generic;
using System.Linq;
using ASMLite.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

namespace ASMLite.Tests.Editor
{
    internal static class ASMLiteSmokeAv3Preflight
    {
        private const int FullControllerFxLayerType = 5;
        private const string BackupPrefix = "ASMLite_Bak_S";

        internal static bool TryPrepare(
            VRCAvatarDescriptor avatar,
            bool allowProcessedGraph,
            int maxSampleCount,
            out VRCExpressionParameters.Parameter[] savedParameters,
            out string[] excludedAnimatorDrivenParameters,
            out string detail)
        {
            savedParameters = Array.Empty<VRCExpressionParameters.Parameter>();
            excludedAnimatorDrivenParameters = Array.Empty<string>();
            var component = avatar.GetComponentInChildren<ASMLiteComponent>(true);
            var avatarFx = FindAvatarFx(avatar);
            VRCExpressionParameters backupParameters;
            AnimatorController fullControllerFx = null;

            // A processed descriptor carries the ASM-Lite control in both the merged schema and FX.
            if (allowProcessedGraph && HasControlParameter(avatar.expressionParameters) && HasFxControlParameter(avatarFx))
            {
                backupParameters = avatar.expressionParameters;
                if (IsShippedTemplate(avatarFx, backupParameters))
                {
                    detail = $"review-required: AV3 save/load harness could not inspect processed FX and expression parameters on avatar '{avatar.name}'.";
                    return false;
                }
            }
            else if (!TryReadLiveFullController(component, out fullControllerFx, out backupParameters))
            {
                detail = $"review-required: AV3 save/load harness could not inspect live ASM-Lite FullController FX and expression parameters on avatar '{avatar.name}'. Rebuild before running the harness.";
                return false;
            }

            if (component != null && !component.includeGoGoLocoEmoteParameters)
            {
                string unexpectedBackup = backupParameters.parameters.FirstOrDefault(parameter => IsGoGoLocoEmoteBackup(parameter?.name))?.name;
                if (unexpectedBackup != null)
                {
                    detail = $"review-required: AV3 save/load harness found '{unexpectedBackup}' with GoGo Loco emote backup disabled on avatar '{avatar.name}'. Rebuild before running the harness.";
                    return false;
                }
            }

            savedParameters = SelectStableSavedParameters(
                avatar.expressionParameters, avatarFx, maxSampleCount, out excludedAnimatorDrivenParameters, fullControllerFx);
            if (savedParameters.Length == 0)
            {
                detail = $"review-required: AV3 save/load harness found no stable direct-write saved Bool/Int/Float parameters on avatar '{avatar.name}'.";
                return false;
            }

            return TryAssertBackupCoverage(savedParameters, backupParameters, out detail);
        }

        private static bool TryReadLiveFullController(
            ASMLiteComponent component, out AnimatorController fx, out VRCExpressionParameters parameters)
        {
            fx = null;
            parameters = null;
            var vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(component != null ? component.gameObject : null);
            if (vf == null)
                return false;

            using var serialized = new SerializedObject(vf);
            var controllers = serialized.FindProperty(ASMLiteDriftProbe.ControllersArrayPath);
            var parameterEntries = serialized.FindProperty(ASMLiteDriftProbe.ParametersArrayPath);
            var layerType = serialized.FindProperty(ASMLiteDriftProbe.ControllerTypePath);
            if (controllers == null || !controllers.isArray || controllers.arraySize != 1
                || parameterEntries == null || !parameterEntries.isArray || parameterEntries.arraySize != 1
                || layerType == null || layerType.intValue != FullControllerFxLayerType)
            {
                return false;
            }

            fx = ReadReference<AnimatorController>(serialized, ASMLiteDriftProbe.ControllerObjectRefPath);
            parameters = ReadReference<VRCExpressionParameters>(serialized, ASMLiteDriftProbe.ParametersObjectRefPath)
                ?? ReadReference<VRCExpressionParameters>(serialized, ASMLiteDriftProbe.ParameterObjectRefPath)
                ?? ReadReference<VRCExpressionParameters>(serialized, ASMLiteDriftProbe.ParameterLegacyObjectRefPath);
            return HasFxControlParameter(fx) && HasControlParameter(parameters) && !IsShippedTemplate(fx, parameters);
        }

        private static T ReadReference<T>(SerializedObject serialized, string path) where T : UnityEngine.Object
        {
            var property = serialized.FindProperty(path);
            return property != null && property.propertyType == SerializedPropertyType.ObjectReference
                ? property.objectReferenceValue as T
                : null;
        }

        private static bool IsShippedTemplate(AnimatorController fx, VRCExpressionParameters parameters)
        {
            return AssetDatabase.GetAssetPath(fx) == ASMLiteAssetPaths.FXController
                || AssetDatabase.GetAssetPath(parameters) == ASMLiteAssetPaths.ExprParams;
        }

        private static bool HasControlParameter(VRCExpressionParameters parameters)
        {
            return parameters != null && parameters.parameters != null && Array.Exists(parameters.parameters,
                parameter => parameter != null && parameter.valueType == VRCExpressionParameters.ValueType.Int
                    && parameter.name == ASMLiteAv3RuntimeBridge.ASMLiteControlParameterName);
        }

        private static bool HasFxControlParameter(AnimatorController fx)
        {
            return fx != null && Array.Exists(fx.parameters, parameter => parameter.type == AnimatorControllerParameterType.Int
                && parameter.name == ASMLiteAv3RuntimeBridge.ASMLiteControlParameterName);
        }

        private static AnimatorController FindAvatarFx(VRCAvatarDescriptor avatar)
        {
            foreach (var layer in avatar.baseAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>())
            {
                if (layer.type != VRCAvatarDescriptor.AnimLayerType.FX || layer.isDefault)
                    continue;

                var controller = layer.animatorController;
                while (controller is AnimatorOverrideController overrides)
                    controller = overrides.runtimeAnimatorController;
                return controller as AnimatorController;
            }

            return null;
        }

        private static bool IsGoGoLocoEmoteBackup(string name)
        {
            if (name == null || !name.StartsWith(BackupPrefix, StringComparison.Ordinal))
                return false;

            int separator = name.IndexOf('_', BackupPrefix.Length);
            return separator >= 0 && ASMLiteBuilder.IsGoGoLocoEmoteControl(name.Substring(separator + 1));
        }

        internal static VRCExpressionParameters.Parameter[] SelectStableSavedParameters(
            VRCExpressionParameters expressionParameters,
            AnimatorController controller,
            int maxSampleCount,
            out string[] excludedAnimatorDrivenParameters,
            AnimatorController additionalController = null)
        {
            var candidates = EnumerateCandidates(expressionParameters, saved: true).ToArray();
            excludedAnimatorDrivenParameters = Array.Empty<string>();
            if (candidates.Length == 0)
                return candidates;

            if (controller != null || additionalController != null)
            {
                var targetNames = new HashSet<string>(candidates.Select(parameter => parameter.name), StringComparer.Ordinal);
                var drivenNames = new HashSet<string>(StringComparer.Ordinal);
                CollectDrivenNames(controller, targetNames, drivenNames);
                if (additionalController != controller)
                    CollectDrivenNames(additionalController, targetNames, drivenNames);
                if (drivenNames.Count > 0)
                {
                    excludedAnimatorDrivenParameters = candidates.Where(parameter => drivenNames.Contains(parameter.name))
                        .Select(parameter => parameter.name).ToArray();
                    candidates = candidates.Where(parameter => !drivenNames.Contains(parameter.name)).ToArray();
                }
            }

            var sampled = SampleByType(candidates, maxSampleCount);
            var selectedNames = new HashSet<string>(sampled.Select(parameter => parameter.name), StringComparer.Ordinal);
            // Exercise all stable VRCFury toggles, even those outside the ordinary sample.
            sampled.AddRange(candidates.Where(parameter => IsVrcFuryCreatedStableToggleParameterName(parameter.name)
                && selectedNames.Add(parameter.name)));
            return sampled.ToArray();
        }

        internal static VRCExpressionParameters.Parameter[] SelectParameters(
            VRCExpressionParameters expressionParameters, bool saved, int maxCount)
        {
            return SampleByType(EnumerateCandidates(expressionParameters, saved).ToArray(), maxCount).ToArray();
        }

        private static IEnumerable<VRCExpressionParameters.Parameter> EnumerateCandidates(
            VRCExpressionParameters expressionParameters, bool saved)
        {
            return (expressionParameters?.parameters ?? Array.Empty<VRCExpressionParameters.Parameter>())
                .Where(parameter => IsDirectWriteCandidate(parameter) && parameter.saved == saved)
                .GroupBy(parameter => parameter.name, StringComparer.Ordinal)
                .Select(group => group.First());
        }

        private static List<VRCExpressionParameters.Parameter> SampleByType(
            VRCExpressionParameters.Parameter[] candidates, int maxCount)
        {
            int limit = Math.Min(candidates.Length, Math.Max(0, maxCount));
            var selected = new List<VRCExpressionParameters.Parameter>(limit);
            var typeOrder = new[]
            {
                VRCExpressionParameters.ValueType.Bool,
                VRCExpressionParameters.ValueType.Int,
                VRCExpressionParameters.ValueType.Float,
            };
            while (selected.Count < limit)
            {
                foreach (var type in typeOrder)
                {
                    if (selected.Count >= limit)
                        break;
                    foreach (var candidate in candidates)
                    {
                        if (candidate.valueType != type || selected.Contains(candidate))
                            continue;
                        selected.Add(candidate);
                        break;
                    }
                }
            }
            return selected;
        }

        private static void CollectDrivenNames(AnimatorController controller, ISet<string> targets, ISet<string> driven)
        {
            if (controller == null)
                return;

            foreach (var layer in controller.layers)
            {
                if (layer?.stateMachine != null && !IsAsmLiteGeneratedAnimatorLayerName(layer.name))
                    CollectDrivenNames(layer.stateMachine, targets, driven);
            }
        }

        private static void CollectDrivenNames(AnimatorStateMachine machine, ISet<string> targets, ISet<string> driven)
        {
            if (machine == null)
                return;

            CollectDrivenNames(machine.behaviours, targets, driven);
            foreach (var child in machine.states)
            {
                if (child.state != null)
                    CollectDrivenNames(child.state.behaviours, targets, driven);
            }
            foreach (var child in machine.stateMachines)
                CollectDrivenNames(child.stateMachine, targets, driven);
        }

        private static void CollectDrivenNames(StateMachineBehaviour[] behaviours, ISet<string> targets, ISet<string> driven)
        {
            foreach (var driver in (behaviours ?? Array.Empty<StateMachineBehaviour>()).OfType<VRCAvatarParameterDriver>())
            {
                foreach (var parameter in driver.parameters ?? Enumerable.Empty<VRC_AvatarParameterDriver.Parameter>())
                {
                    if (targets.Contains(parameter.name))
                        driven.Add(parameter.name);
                }
            }
        }

        private static bool IsAsmLiteGeneratedAnimatorLayerName(string layerName)
        {
            if (string.IsNullOrEmpty(layerName))
                return false;
            if (layerName.StartsWith("ASMLite_", StringComparison.Ordinal))
                return true;

            const string prefix = "[VF";
            int end = layerName.IndexOf("] ASMLite_", StringComparison.Ordinal);
            return end > prefix.Length && layerName.StartsWith(prefix, StringComparison.Ordinal)
                && layerName.Substring(prefix.Length, end - prefix.Length).All(char.IsDigit);
        }

        private static bool IsDirectWriteCandidate(VRCExpressionParameters.Parameter parameter)
        {
            if (parameter == null || string.IsNullOrWhiteSpace(parameter.name))
                return false;

            string name = parameter.name;
            // Runtime-owned values aren't safe direct-write targets, even with emote backup enabled.
            if (name.StartsWith("ASMLite_", StringComparison.Ordinal) || name.StartsWith("Go/", StringComparison.Ordinal)
                || name.IndexOf("_SyncData", StringComparison.Ordinal) >= 0 || name.IndexOf("_SyncIndex", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            switch (name)
            {
                case "VRCEmote":
                case "VRCFaceBlendH":
                case "VRCFaceBlendV":
                case "GestureLeft":
                case "GestureRight":
                case "Viseme":
                case "TrackingType":
                case "VRMode":
                    return false;
                default:
                    return parameter.valueType == VRCExpressionParameters.ValueType.Bool
                        || parameter.valueType == VRCExpressionParameters.ValueType.Int
                        || parameter.valueType == VRCExpressionParameters.ValueType.Float;
            }
        }

        private static bool IsVrcFuryCreatedStableToggleParameterName(string parameterName)
        {
            if (!parameterName.StartsWith("VF", StringComparison.Ordinal))
                return false;

            int index = 2;
            while (index < parameterName.Length && char.IsDigit(parameterName[index]))
                index++;

            if (index == 2 || index >= parameterName.Length || parameterName[index] != '_')
                return false;

            string tail = parameterName.Substring(index + 1);
            return !tail.StartsWith("SyncIndex", StringComparison.Ordinal)
                && tail.IndexOf("SyncData", StringComparison.Ordinal) < 0;
        }

        internal static bool TryAssertBackupCoverage(
            IEnumerable<VRCExpressionParameters.Parameter> savedParameters,
            VRCExpressionParameters backupParameters,
            out string detail)
        {
            var requiredBackupNames = savedParameters.Select(parameter => $"{BackupPrefix}1_{parameter.name}").ToArray();
            var available = new HashSet<string>((backupParameters.parameters ?? Array.Empty<VRCExpressionParameters.Parameter>())
                .Where(parameter => parameter != null).Select(parameter => parameter.name), StringComparer.Ordinal);
            var missing = requiredBackupNames.Where(name => !available.Contains(name)).ToArray();
            if (missing.Length == 0)
            {
                detail = $"AV3 save/load generated coverage check passed for saved parameters: {string.Join(", ", requiredBackupNames)}.";
                return true;
            }

            detail = "review-required: AV3 save/load harness selected saved parameters without generated ASM-Lite backup coverage. "
                + $"Missing slot 1 backup parameters: {string.Join(", ", missing)}. "
                + "Reset parameter exclusions and rebuild before running the harness so VRCFury toggle parameters selected by the harness are saved.";
            return false;
        }
    }
}
