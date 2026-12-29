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
        private static bool TryRestoreMutationRecord(ToggleMutationRecord record)
        {
            if (record.ComponentInstanceId == 0)
                return false;

            var component = EditorUtility.InstanceIDToObject(record.ComponentInstanceId) as Component;
            if (component == null)
                return false;

            using var so = new SerializedObject(component);
            if (!TryResolveToggleProperties(so, record.TogglePropertyPath, out var useGlobalProp, out var globalParamProp))
                return false;

            useGlobalProp.boolValue = record.OriginalUseGlobalParam;
            globalParamProp.stringValue = record.OriginalGlobalParam ?? string.Empty;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(component);

            return true;
        }

        internal static void QueueStartupRestoreForEditorLoad()
        {
            TryQueueStartupRestore();
        }

        private static bool TryQueueStartupRestore()
        {
            if (!HasPendingRestoreState())
                return false;

            if (s_startupRestoreQueued)
                return false;

            s_startupRestoreQueued = true;
            EditorApplication.delayCall += OnStartupRestore;
            return true;
        }

        private static void OnStartupRestore()
        {
            ExecuteStartupRestoreAttempt();
        }

        private static RestoreReport ExecuteStartupRestoreAttempt()
        {
            s_startupRestoreQueued = false;

            try
            {
                var toggleRestore = RestorePendingMutations(warnOnNoData: false);
                var fullControllerRestore = RestorePendingFullControllerGlobalMutations(warnOnNoData: false);
                var restore = new RestoreReport(
                    toggleRestore.RestoredCount + fullControllerRestore.RestoredCount,
                    toggleRestore.UnresolvedCount + fullControllerRestore.UnresolvedCount,
                    toggleRestore.MalformedPayload || fullControllerRestore.MalformedPayload);
                if (restore.MalformedPayload)
                {
                    Debug.LogWarning("[ASM-Lite] Toggle broker startup restore skipped malformed payload and cleared stale restore state.");
                }
                else if (restore.RestoredCount == 0 && restore.UnresolvedCount == 0)
                {
                    Debug.Log("[ASM-Lite] Toggle broker startup restore no-op: no pending restore state was found.");
                }
                else
                {
                    Debug.Log($"[ASM-Lite] Toggle broker startup restore complete: restored={restore.RestoredCount}, unresolved={restore.UnresolvedCount}.");
                }

                return restore;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ASM-Lite] Toggle broker startup restore failed and left pending state for next enrollment cleanup. ({ex.GetType().Name}: {ex.Message})");
                return new RestoreReport(0, 0, malformedPayload: false);
            }
        }

        private static void QueueDelayedRestore()
        {
            if (s_restoreDelayQueued)
                return;

            s_restoreDelayQueued = true;
            EditorApplication.delayCall += OnDelayedRestore;
        }

        private static void CancelDelayedRestoreQueue()
        {
            if (!s_restoreDelayQueued)
                return;

            EditorApplication.delayCall -= OnDelayedRestore;
            s_restoreDelayQueued = false;
        }

        private static void OnDelayedRestore()
        {
            s_restoreDelayQueued = false;
            RestorePendingMutations(warnOnNoData: false);
            RestorePendingFullControllerGlobalMutations(warnOnNoData: false);
        }

        private static void PersistPendingRestoreRecords(List<ToggleMutationRecord> records)
        {
            string payload = SerializeMutationRecords(records);
            if (string.IsNullOrEmpty(payload))
            {
                SessionState.EraseString(SessionRestoreKey);
                return;
            }

            SessionState.SetString(SessionRestoreKey, payload);
        }

        private static string SerializeMutationRecords(List<ToggleMutationRecord> records)
        {
            if (records == null || records.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            sb.Append("{\"entries\":[");
            for (int i = 0; i < records.Count; i++)
            {
                if (i > 0)
                    sb.Append(',');

                var record = records[i];
                sb.Append('{')
                    .Append("\"componentInstanceId\":").Append(record.ComponentInstanceId).Append(',')
                    .Append("\"objectPath\":\"").Append(EscapeJson(record.ObjectPath)).Append("\",")
                    .Append("\"togglePropertyPath\":\"").Append(EscapeJson(record.TogglePropertyPath)).Append("\",")
                    .Append("\"originalUseGlobalParam\":").Append(record.OriginalUseGlobalParam ? "true" : "false").Append(',')
                    .Append("\"originalGlobalParam\":\"").Append(EscapeJson(record.OriginalGlobalParam)).Append("\",")
                    .Append("\"assignedGlobalParam\":\"").Append(EscapeJson(record.AssignedGlobalParam)).Append("\"")
                    .Append('}');
            }

            sb.Append("]}");
            return sb.ToString();
        }

        private static bool TryDeserializeMutationRecords(string payload, out List<ToggleMutationRecord> records)
        {
            records = new List<ToggleMutationRecord>();

            if (string.IsNullOrWhiteSpace(payload))
                return false;

            MatchCollection matches = s_restoreEntryRegex.Matches(payload);
            if (matches.Count == 0)
                return false;

            for (int i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                if (!match.Success)
                    continue;

                if (!int.TryParse(match.Groups["id"].Value, out int componentInstanceId) || componentInstanceId == 0)
                    continue;

                string togglePropertyPath = UnescapeJson(match.Groups["togglePath"].Value);
                if (string.IsNullOrEmpty(togglePropertyPath))
                    continue;

                records.Add(new ToggleMutationRecord(
                    componentInstanceId,
                    UnescapeJson(match.Groups["objectPath"].Value),
                    togglePropertyPath,
                    string.Equals(match.Groups["useGlobal"].Value, "true", StringComparison.Ordinal),
                    UnescapeJson(match.Groups["originalGlobal"].Value),
                    UnescapeJson(match.Groups["assignedGlobal"].Value)));
            }

            return records.Count > 0;
        }

        private static void PersistPendingFullControllerGlobalRestoreRecords(List<FullControllerGlobalRestoreEntry> records)
        {
            if (records == null || records.Count == 0)
            {
                SessionState.EraseString(FullControllerGlobalRestoreKey);
                return;
            }

            var payload = new FullControllerGlobalRestorePayload { entries = records.ToArray() };
            SessionState.SetString(FullControllerGlobalRestoreKey, JsonUtility.ToJson(payload));
        }

        private static bool TryRestoreFullControllerGlobalMutation(FullControllerGlobalRestoreEntry entry)
        {
            if (entry == null || entry.componentInstanceId == 0 || string.IsNullOrEmpty(entry.fullControllerPropertyPath))
                return false;

            var component = EditorUtility.InstanceIDToObject(entry.componentInstanceId) as Component;
            if (component == null)
                return false;

            using var so = new SerializedObject(component);
            var globalParamsProperty = so.FindProperty(entry.fullControllerPropertyPath + ".globalParams");
            if (globalParamsProperty == null || !globalParamsProperty.isArray)
                return false;

            WriteStringArray(globalParamsProperty, entry.originalGlobalParams ?? Array.Empty<string>());
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(component);
            return true;
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }

            return sb.ToString();
        }

        private static string UnescapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c != '\\' || i == value.Length - 1)
                {
                    sb.Append(c);
                    continue;
                }

                char next = value[++i];
                switch (next)
                {
                    case '\\':
                        sb.Append('\\');
                        break;
                    case '"':
                        sb.Append('"');
                        break;
                    case 'n':
                        sb.Append('\n');
                        break;
                    case 'r':
                        sb.Append('\r');
                        break;
                    case 't':
                        sb.Append('\t');
                        break;
                    default:
                        sb.Append(next);
                        break;
                }
            }

            return sb.ToString();
        }
    }
}
