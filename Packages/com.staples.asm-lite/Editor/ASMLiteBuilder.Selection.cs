using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    public static partial class ASMLiteBuilder
    {
        /// <summary>
        /// Reads the final avatar parameter schema from the descriptor's expression
        /// parameters snapshot.
        ///
        /// Names are consumed exactly as emitted (opaque canonical identifiers): no
        /// renaming or prefix rewriting is applied. Empty entries and ASMLite_-prefixed
        /// entries are filtered out to avoid self-referential backup loops.
        ///
        /// Returns an empty list (not null) if expressionParameters is unassigned.
        /// </summary>
        internal static List<VRCExpressionParameters.Parameter> GetFinalAvatarParams(VRCAvatarDescriptor avDesc)
        {
            return GetFinalAvatarParams(avDesc, null, out _);
        }

        internal static List<VRCExpressionParameters.Parameter> GetFinalAvatarParams(
            VRCAvatarDescriptor avDesc,
            HashSet<string> excludedCanonicalNames,
            out int matchedExclusionCount, bool processed = false)
        {
            matchedExclusionCount = 0;

            var exprParams = avDesc?.expressionParameters;
            if (exprParams?.parameters == null)
                return new List<VRCExpressionParameters.Parameter>();

            var result = new List<VRCExpressionParameters.Parameter>(exprParams.parameters.Length);
            var matchedNames = excludedCanonicalNames != null && excludedCanonicalNames.Count > 0
                ? new HashSet<string>(StringComparer.Ordinal)
                : null;

#if ASM_LITE_VERBOSE
            Debug.Log($"[ASM-Lite] Reading final avatar params from '{UnityEditor.AssetDatabase.GetAssetPath(exprParams)}' ({exprParams.parameters.Length} entries).");
#endif

            foreach (var p in exprParams.parameters)
            {
                if (p == null || string.IsNullOrEmpty(p.name))
                    continue;
                if (ASMLiteGeneratedOwnershipPolicy.IsGeneratedRuntimeName(p.name))
                {
                    if (!processed)
                        Debug.LogWarning($"[ASM-Lite] Skipping expression parameter '{p.name}': already prefixed with 'ASMLite_'. Remove it from the avatar's expression parameters to avoid conflicts.");
                    continue;
                }
                if (matchedNames != null && excludedCanonicalNames.Contains(p.name))
                {
                    matchedNames.Add(p.name);
                    continue;
                }

                result.Add(p);
            }

            matchedExclusionCount = matchedNames?.Count ?? 0;
            return result;
        }

        private readonly struct SelectionPlan
        {
            internal readonly List<VRCExpressionParameters.Parameter> Sources;
            internal readonly BackupNamePlan Storage;
            internal readonly int Matched;

            internal SelectionPlan(List<VRCExpressionParameters.Parameter> sources, BackupNamePlan storage, int matched)
            {
                Sources = sources;
                Storage = storage;
                Matched = matched;
            }
        }

        // Descriptor first, then assigned, planned and FullController inputs. The checklist
        // supplies its existing plan so display labels and the emitted keys cannot diverge.
        internal static List<VRCExpressionParameters.Parameter> DiscoverSources(VRCAvatarDescriptor avatar,
            IEnumerable<VRCExpressionParameters.Parameter> descriptor,
            (ASMLiteToggleNameBroker.ToggleCandidate Candidate, string Name)[] planned = null)
        {
            var sources = new List<VRCExpressionParameters.Parameter>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(IEnumerable<VRCExpressionParameters.Parameter> inputs)
            {
                foreach (var p in inputs)
                    if (!string.IsNullOrWhiteSpace(p?.name) && !ASMLiteGeneratedOwnershipPolicy.IsGeneratedRuntimeName(p.name)
                        && seen.Add(p.name))
                        sources.Add(p);
            }
            if (descriptor != null) Add(descriptor);
            if (avatar == null) return sources;
            var root = avatar.gameObject;
            Add(ASMLiteToggleNameBroker.DiscoverAssignedToggleExpressionParameters(root, requireAsmLiteScope: false));
            Add(planned == null ? ASMLiteToggleNameBroker.DiscoverPlannedToggleExpressionParameters(root, avatar, requireAsmLiteScope: false)
                : ASMLiteToggleNameBroker.ProjectPlannedToggles(planned));
            Add(ASMLiteToggleNameBroker.DiscoverStableFullControllerExpressionParameters(root, requireAsmLiteScope: false));
            Add(ASMLiteToggleNameBroker.DiscoverPlannedFullControllerExpressionParameters(root, requireAsmLiteScope: false));
            return sources;
        }

        private static SelectionPlan PlanSelection(List<VRCExpressionParameters.Parameter> sources,
            ASMLiteMigrationContinuityService.ComponentCustomizationSnapshot settings,
            VRCExpressionParameters.Parameter[] history)
        {
            var requested = new HashSet<string>(StringComparer.Ordinal);
            if (settings.UseParameterExclusions && settings.ExcludedParameterNames != null)
                foreach (string name in settings.ExcludedParameterNames)
                    if (!string.IsNullOrWhiteSpace(name)) requested.Add(name);
            var mappings = ASMLiteToggleNameBroker.GetLatestGlobalParamMappings();
            var excluded = ExpandExcludedNamesWithToggleMappings(requested, mappings);
            int matched = 0;
            if (requested.Count > 0)
            {
                var present = new HashSet<string>(sources.Select(p => p.name), StringComparer.Ordinal);
                foreach (var pair in mappings)
                {
                    if (present.Contains(pair.OriginalGlobalParam)) present.Add(pair.AssignedGlobalParam);
                    else if (present.Contains(pair.AssignedGlobalParam)) present.Add(pair.OriginalGlobalParam);
                }
                matched = requested.Count(present.Contains);
                sources.RemoveAll(p => excluded.Contains(p.name));
            }
            ApplyEmotePolicy(sources, excluded, settings.IncludeGoGoLocoEmoteParameters);
            var storage = ASMLiteMigrationContinuityService.BuildBackupNamePlan(settings.SlotCount, sources, history, mappings, excluded);
            return new SelectionPlan(sources, storage, matched);
        }

        private static VRCExpressionParameters.Parameter[] LoadHistory(string path) => path == null
            ? Array.Empty<VRCExpressionParameters.Parameter>()
            : AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path)?.parameters;

        internal static ParameterExclusionReport ResolveParameterExclusions(ASMLiteComponent component, int matchedCount)
        {
            if (component == null || !component.useParameterExclusions)
                return new ParameterExclusionReport(enabled: false, rawRequestedCount: 0, requestedCount: 0, matchedCount: 0, ignoredSanitizationCount: 0, ignoredStaleCount: 0, canonicalExcludedNames: new HashSet<string>(StringComparer.Ordinal));

            var rawNames = component.excludedParameterNames;
            int rawRequestedCount = rawNames?.Length ?? 0;

            var canonicalNames = new HashSet<string>(StringComparer.Ordinal);
            int ignoredSanitizationCount = 0;

            if (rawNames != null)
            {
                for (int i = 0; i < rawNames.Length; i++)
                {
                    string candidate = rawNames[i];
                    if (string.IsNullOrWhiteSpace(candidate))
                    {
                        ignoredSanitizationCount++;
                        continue;
                    }

                    if (!canonicalNames.Add(candidate))
                    {
                        ignoredSanitizationCount++;
                    }
                }
            }

            int clampedMatchedCount = matchedCount;
            if (clampedMatchedCount < 0)
                clampedMatchedCount = 0;
            if (clampedMatchedCount > canonicalNames.Count)
                clampedMatchedCount = canonicalNames.Count;

            int ignoredStaleCount = canonicalNames.Count - clampedMatchedCount;

            return new ParameterExclusionReport(
                enabled: true,
                rawRequestedCount: rawRequestedCount,
                requestedCount: canonicalNames.Count,
                matchedCount: clampedMatchedCount,
                ignoredSanitizationCount: ignoredSanitizationCount,
                ignoredStaleCount: ignoredStaleCount,
                canonicalExcludedNames: canonicalNames);
        }

        // GoGo Loco restores its emote value independently after a preset action.
        // Keep both controls out of drivers and legacy storage, not the avatar schema.
        private const string EmoteValue = "Go/Float";
        private const string EmoteTrigger = "Go/VRCEmote";

        internal static bool IsGoGoLocoEmoteControl(string name) => name == EmoteValue || name == EmoteTrigger;

        private static void ApplyEmotePolicy(List<VRCExpressionParameters.Parameter> selected,
            HashSet<string> excluded, bool includeEmotes)
        {
            if (includeEmotes) return;
            selected.RemoveAll(p => IsGoGoLocoEmoteControl(p.name));
            excluded.Add(EmoteValue);
            excluded.Add(EmoteTrigger);
        }

        private static HashSet<string> ExpandExcludedNamesWithToggleMappings(HashSet<string> excludedCanonicalNames,
            ASMLiteToggleNameBroker.GlobalParamMapping[] mappings)
        {
            var expanded = excludedCanonicalNames != null
                ? new HashSet<string>(excludedCanonicalNames, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);

            if (expanded.Count == 0)
                return expanded;

            if (mappings == null || mappings.Length == 0)
                return expanded;

            for (int i = 0; i < mappings.Length; i++)
            {
                var mapping = mappings[i];
                if (string.IsNullOrWhiteSpace(mapping.OriginalGlobalParam)
                    || string.IsNullOrWhiteSpace(mapping.AssignedGlobalParam))
                    continue;

                bool excludeOriginal = expanded.Contains(mapping.OriginalGlobalParam);
                bool excludeAssigned = expanded.Contains(mapping.AssignedGlobalParam);
                if (!excludeOriginal && !excludeAssigned)
                    continue;

                expanded.Add(mapping.OriginalGlobalParam);
                expanded.Add(mapping.AssignedGlobalParam);
            }

            return expanded;
        }
    }
}
