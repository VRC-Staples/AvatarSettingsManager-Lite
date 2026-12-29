using System;
using System.Collections.Generic;
using System.Linq;

namespace ASMLite.Editor
{
    internal static class ASMLiteParameterBackupPresetResolver
    {
        internal const string NoneExcludedPresetId = "none-excluded";
        internal const string SingleVisiblePresetId = "single-visible";
        internal const string FirstTwoVisiblePresetId = "first-two-visible";

        private static readonly string[] s_stablePresetIds =
        {
            FirstTwoVisiblePresetId,
            NoneExcludedPresetId,
            SingleVisiblePresetId,
        };

        internal static string[] StablePresetIds => s_stablePresetIds
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        internal static bool TryResolvePresetExcludedNames(
            string presetId,
            IEnumerable<string> visibleParameterOptions,
            out string[] excludedParameterNames,
            out string errorMessage)
        {
            excludedParameterNames = Array.Empty<string>();
            errorMessage = string.Empty;

            string normalizedPresetId = string.IsNullOrWhiteSpace(presetId) ? string.Empty : presetId.Trim();
            if (string.IsNullOrEmpty(normalizedPresetId))
            {
                errorMessage = "Parameter backup preset ID is required.";
                return false;
            }

            switch (normalizedPresetId)
            {
                case NoneExcludedPresetId:
                    excludedParameterNames = Array.Empty<string>();
                    return true;
                case SingleVisiblePresetId:
                    return TryResolveFirstVisibleOptions(
                        visibleParameterOptions,
                        1,
                        out excludedParameterNames,
                        out errorMessage,
                        $"parameter backup preset ID '{normalizedPresetId}'");
                case FirstTwoVisiblePresetId:
                    return TryResolveFirstVisibleOptions(
                        visibleParameterOptions,
                        2,
                        out excludedParameterNames,
                        out errorMessage,
                        $"parameter backup preset ID '{normalizedPresetId}'");
                default:
                    errorMessage = $"Unknown parameter backup preset ID '{normalizedPresetId}'. Known preset IDs: {string.Join(", ", StablePresetIds)}.";
                    return false;
            }
        }

        internal static string[] ResolvePresetExcludedNames(
            string presetId,
            IEnumerable<string> visibleParameterOptions)
        {
            if (TryResolvePresetExcludedNames(presetId, visibleParameterOptions, out var excludedParameterNames, out var errorMessage))
                return excludedParameterNames;

            throw new InvalidOperationException(errorMessage);
        }

        internal static bool TryResolveExactExcludedNames(
            IEnumerable<string> exactVisibleNames,
            IEnumerable<string> visibleParameterOptions,
            out string[] excludedParameterNames,
            out string errorMessage,
            string sourceLabel = "exact parameter backup exclusion names")
        {
            excludedParameterNames = Array.Empty<string>();
            errorMessage = string.Empty;

            if (exactVisibleNames == null)
                return true;

            var visible = new HashSet<string>(
                visibleParameterOptions ?? Array.Empty<string>(), StringComparer.Ordinal);
            visible.RemoveWhere(string.IsNullOrWhiteSpace);

            // Exact identity wins. Normalize only for legacy input that isn't a visible key.
            Dictionary<string, string> friendlyNames = null;
            var resolved = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var missing = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string requested in exactVisibleNames)
            {
                if (string.IsNullOrWhiteSpace(requested))
                    continue;

                string parameterName = requested;
                if (!visible.Contains(requested))
                {
                    friendlyNames ??= BuildFriendlyNameLookup(visible);
                    if (!friendlyNames.TryGetValue(NormalizeFriendlyName(requested), out parameterName))
                    {
                        missing.Add(requested);
                        continue;
                    }

                    if (parameterName == null)
                    {
                        errorMessage = $"Unable to resolve {sourceLabel}; ambiguous visible parameter backup option '{requested}'. Use an exact visible name.";
                        return false;
                    }
                }

                if (seen.Add(parameterName))
                    resolved.Add(parameterName);
            }

            if (missing.Count > 0)
            {
                errorMessage = $"Unable to resolve {sourceLabel}; missing visible parameter backup option(s): {string.Join(", ", missing)}.";
                return false;
            }

            excludedParameterNames = resolved.Count == 0 ? Array.Empty<string>() : resolved.ToArray();
            return true;
        }

        internal static string[] ResolveExactExcludedNames(
            IEnumerable<string> exactVisibleNames,
            IEnumerable<string> visibleParameterOptions)
        {
            if (TryResolveExactExcludedNames(exactVisibleNames, visibleParameterOptions, out var excludedParameterNames, out var errorMessage))
                return excludedParameterNames;

            throw new InvalidOperationException(errorMessage);
        }

        private static bool TryResolveFirstVisibleOptions(
            IEnumerable<string> visibleParameterOptions,
            int requiredCount,
            out string[] excludedParameterNames,
            out string errorMessage,
            string sourceLabel)
        {
            excludedParameterNames = Array.Empty<string>();
            errorMessage = string.Empty;

            string[] visibleNames = SortVisibleNames(visibleParameterOptions);
            if (visibleNames.Length < requiredCount)
            {
                errorMessage = $"Unable to resolve {sourceLabel}; requires at least {requiredCount} visible parameter backup option(s), but found {visibleNames.Length}.";
                return false;
            }

            excludedParameterNames = visibleNames.Take(requiredCount).ToArray();
            return true;
        }

        internal static string[] SortVisibleNames(IEnumerable<string> names)
        {
            if (names == null)
                return Array.Empty<string>();

            return names
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }

        private static string NormalizeFriendlyName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            string normalized = name.Trim().Replace('\\', '/');
            while (normalized.Contains("//"))
                normalized = normalized.Replace("//", "/");

            var segments = normalized
                .Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => segment.Trim())
                .Where(segment => segment.Length > 0)
                .ToArray();

            return segments.Length == 0
                ? string.Empty
                : string.Join("/", segments);
        }

        private static Dictionary<string, string> BuildFriendlyNameLookup(HashSet<string> visibleNames)
        {
            var lookup = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in visibleNames)
            {
                string friendly = NormalizeFriendlyName(name);
                if (friendly.Length > 0 && !lookup.TryAdd(friendly, name))
                    lookup[friendly] = null; // Multiple distinct keys share this friendly spelling.
            }

            return lookup;
        }
    }
}
