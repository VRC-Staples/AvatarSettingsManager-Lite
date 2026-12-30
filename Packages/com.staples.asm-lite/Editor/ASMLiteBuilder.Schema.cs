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
        /// Builds the expression parameter payload for ASM-Lite.
        ///
        /// Generated params (controls + active backup schema) are always emitted first.
        /// Legacy backup params from an existing asset are appended if they are not part
        /// of the current schema. This preserves previously saved slot values when users
        /// increase slot count and also change avatar parameter schema in the same rebuild.
        ///
        /// Only legacy backup params are preserved. Legacy control params are not kept.
        /// If a generated backup name exists, generated wins and legacy is ignored.
        /// </summary>
        internal static bool TryParseBackupName(string backupName, out ParsedBackupName parsed)
        {
            parsed = default;

            if (string.IsNullOrWhiteSpace(backupName))
                return false;

            const string prefix = "ASMLite_Bak_S";
            if (!backupName.StartsWith(prefix, StringComparison.Ordinal))
                return false;

            int slotStart = prefix.Length;
            int underscoreIndex = backupName.IndexOf('_', slotStart);
            if (underscoreIndex <= slotStart)
                return false;

            string slotSegment = backupName.Substring(slotStart, underscoreIndex - slotStart);
            if (!int.TryParse(slotSegment, out int slot) || slot <= 0)
                return false;

            string source = backupName.Substring(underscoreIndex + 1);
            if (string.IsNullOrWhiteSpace(source))
                return false;

            parsed = new ParsedBackupName(slot, source);
            return true;
        }

        private static void PopulateExpressionParams(VRCExpressionParameters paramsAsset, BackupNamePlan plan)
        {
            if (paramsAsset == null)
                throw new InvalidOperationException("[ASM-Lite] Avatar-owned expression parameters are missing.");

            paramsAsset.parameters = CreateExpressionSchema(plan);
            EditorUtility.SetDirty(paramsAsset);
        }

        private static VRCExpressionParameters.Parameter[] CreateExpressionSchema(BackupNamePlan plan)
        {
            var generated = new VRCExpressionParameters.Parameter[1 + plan.Backups.Count];

            // The shared trigger is neither persistent nor network-synced.
            generated[0] = new VRCExpressionParameters.Parameter
            {
                name = CtrlParam,
                valueType = VRCExpressionParameters.ValueType.Int,
                defaultValue = 0f,
                saved = false,
                networkSynced = false,
            };
            plan.Backups.CopyTo(generated, 1);
            return generated;
        }
    }
}
