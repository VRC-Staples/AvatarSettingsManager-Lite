using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using ASMLite;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase.Editor.BuildPipeline;

namespace ASMLite.Editor
{
    internal static partial class ASMLiteToggleNameBroker
    {
        internal static (ToggleCandidate Candidate, string Name)[] PlanDeterministicGlobalNames(
            IReadOnlyList<ToggleCandidate> candidates,
            VRCAvatarDescriptor descriptor,
            out int reservedNameCount,
            out int preflightCollisionAdjustments,
            out int candidateCollisionAdjustments)
        {
            var preReservedNames = BuildPreReservedDescriptorNames(descriptor, out reservedNameCount);
            preflightCollisionAdjustments = 0;
            candidateCollisionAdjustments = 0;

            if (candidates.Count == 0)
                return Array.Empty<(ToggleCandidate, string)>();

            var groupedByBaseName = new Dictionary<string, List<PlannedCandidateAssignment>>(StringComparer.Ordinal);
            for (int i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                string baseName = BuildDeterministicBaseName(candidate.MenuPathHint, candidate.ObjectPath);
                string tieBreakKey = BuildStableCollisionTieBreakKey(candidate);
                int tieBreakComponentId = candidate.Component != null ? candidate.Component.GetInstanceID() : 0;

                var planned = new PlannedCandidateAssignment(i, baseName, tieBreakKey, tieBreakComponentId);
                if (!groupedByBaseName.TryGetValue(baseName, out var group))
                {
                    group = new List<PlannedCandidateAssignment>();
                    groupedByBaseName.Add(baseName, group);
                }

                group.Add(planned);
            }

            var occupiedNames = new HashSet<string>(preReservedNames, StringComparer.Ordinal);

            var orderedBaseNames = new List<string>(groupedByBaseName.Keys);
            orderedBaseNames.Sort(StringComparer.Ordinal);

            var assignedNames = new (ToggleCandidate, string)[candidates.Count];
            int assignmentIndex = 0;
            for (int baseIndex = 0; baseIndex < orderedBaseNames.Count; baseIndex++)
            {
                string baseName = orderedBaseNames[baseIndex];
                var group = groupedByBaseName[baseName];
                group.Sort(ComparePlannedCandidateAssignments);

                for (int rank = 0; rank < group.Count; rank++)
                {
                    var planned = group[rank];
                    string preferredName = rank == 0
                        ? planned.BaseName
                        : $"{planned.BaseName}_{rank + 2}";

                    if (rank > 0)
                        candidateCollisionAdjustments++;

                    int nextSuffix = rank == 0 ? 2 : rank + 3;
                    string assignedName = preferredName;
                    while (!occupiedNames.Add(assignedName))
                    {
                        if (preReservedNames.Contains(assignedName))
                            preflightCollisionAdjustments++;
                        else
                            candidateCollisionAdjustments++;

                        assignedName = $"{planned.BaseName}_{nextSuffix}";
                        nextSuffix++;
                    }

                    assignedNames[assignmentIndex++] = (candidates[planned.OriginalIndex], assignedName);
                }
            }

            return assignedNames;
        }

        private static int ComparePlannedCandidateAssignments(PlannedCandidateAssignment left, PlannedCandidateAssignment right)
        {
            int tieBreakComparison = string.Compare(left.TieBreakKey, right.TieBreakKey, StringComparison.Ordinal);
            if (tieBreakComparison != 0)
                return tieBreakComparison;

            int componentComparison = left.TieBreakComponentId.CompareTo(right.TieBreakComponentId);
            if (componentComparison != 0)
                return componentComparison;

            return left.OriginalIndex.CompareTo(right.OriginalIndex);
        }

        private static string BuildDeterministicBaseName(string menuPath, string objectPath)
        {
            string sanitizedMenuPath = SanitizePathToken(menuPath);
            string sanitizedObjectPath = SanitizePathToken(objectPath);
            return $"{GlobalPrefix}{sanitizedMenuPath}__{sanitizedObjectPath}";
        }

        private static string BuildStableCollisionTieBreakKey(ToggleCandidate candidate)
        {
            string menuPath = candidate.MenuPathHint ?? string.Empty;
            string objectPath = candidate.ObjectPath ?? string.Empty;
            string togglePropertyPath = candidate.TogglePropertyPath ?? string.Empty;
            return string.Concat(menuPath, "\u001F", objectPath, "\u001F", togglePropertyPath);
        }

        private static HashSet<string> BuildPreReservedDescriptorNames(VRCAvatarDescriptor descriptor, out int reservedCount)
        {
            reservedCount = 0;
            var reservedNames = new HashSet<string>(StringComparer.Ordinal);

            if (descriptor == null)
                return reservedNames;

            try
            {
                var expressionParameters = descriptor.expressionParameters;
                var parameters = expressionParameters != null ? expressionParameters.parameters : null;
                if (parameters == null)
                    return reservedNames;

                for (int i = 0; i < parameters.Length; i++)
                {
                    var parameter = parameters[i];
                    string parameterName = parameter != null ? parameter.name : null;
                    if (string.IsNullOrWhiteSpace(parameterName))
                        continue;

                    if (reservedNames.Add(parameterName))
                        reservedCount++;
                }
            }
            catch (Exception ex)
            {
                reservedNames.Clear();
                reservedCount = 0;
                string descriptorName = descriptor.gameObject != null ? descriptor.gameObject.name : "<null-avatar>";
                Debug.LogWarning($"[ASM-Lite] Toggle broker preflight namespace scan failed for avatar '{descriptorName}'. Falling back to zero reserved names. ({ex.GetType().Name}: {ex.Message})");
            }

            return reservedNames;
        }
    }
}
