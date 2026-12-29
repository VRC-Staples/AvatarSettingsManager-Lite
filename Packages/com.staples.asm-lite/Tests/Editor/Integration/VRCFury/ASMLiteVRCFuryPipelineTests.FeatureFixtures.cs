using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Tests.Editor
{
    public partial class ASMLiteVRCFuryPipelineTests
    {
        private static object AddVrcFuryToggle(
            GameObject owner,
            bool useGlobalParam,
            string globalParam,
            string menuPath,
            string name,
            bool defaultOn = false,
            bool saved = true)
        {
            var vrcFuryType = FindRequiredType("VF.Model.VRCFury");
            var toggleType = FindRequiredType("VF.Model.Feature.Toggle");
            var vrcFury = owner.AddComponent(vrcFuryType);
            var toggle = Activator.CreateInstance(toggleType);

            SetField(toggle, "useGlobalParam", useGlobalParam);
            SetField(toggle, "globalParam", globalParam ?? string.Empty);
            if (TrySetField(toggle, "menuPath", menuPath ?? string.Empty))
            {
                SetField(toggle, "name", name ?? string.Empty);
            }
            else
            {
                SetField(toggle, "name", CombineVrcFuryMenuPath(menuPath, name));
            }
            SetField(toggle, "defaultOn", defaultOn);
            SetField(toggle, "saved", saved);
            SetField(vrcFury, "content", toggle);
            return toggle;
        }

        private static object AddVrcFuryFullController(GameObject owner, VRCExpressionParameters parameters, params string[] globalParams)
        {
            return AddVrcFuryFullController(owner, parameters, allNonsyncedAreGlobal: false, globalParams: globalParams);
        }

        private static object AddVrcFuryFullController(
            GameObject owner,
            VRCExpressionParameters parameters,
            bool allNonsyncedAreGlobal,
            params string[] globalParams)
        {
            var vrcFuryType = FindRequiredType("VF.Model.VRCFury");
            var fullControllerType = FindRequiredType("VF.Model.Feature.FullController");
            var vrcFury = owner.AddComponent(vrcFuryType);
            var fullController = Activator.CreateInstance(fullControllerType);

            var prmsField = fullControllerType.GetField("prms", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Type paramsEntryType = null;
            if (prmsField != null)
            {
                var args = prmsField.FieldType.GetGenericArguments();
                if (args.Length > 0)
                    paramsEntryType = args[0];
                else if (prmsField.FieldType.IsArray)
                    paramsEntryType = prmsField.FieldType.GetElementType();
            }

            if (paramsEntryType != null)
            {
                var parametersField = paramsEntryType.GetField("parameters", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.IsNotNull(parametersField, "Expected VRCFury FullController.ParamsEntry.parameters field.");
                var paramsEntry = Activator.CreateInstance(paramsEntryType);
                var guidParams = Activator.CreateInstance(parametersField.FieldType);
                SetField(guidParams, "objRef", parameters);
                parametersField.SetValue(paramsEntry, guidParams);

                var prms = prmsField.GetValue(fullController);
                if (prmsField.FieldType.IsArray)
                {
                    var array = Array.CreateInstance(paramsEntryType, 1);
                    array.SetValue(paramsEntry, 0);
                    prmsField.SetValue(fullController, array);
                }
                else
                {
                    ((System.Collections.IList)prms).Add(paramsEntry);
                }
            }
            else
            {
                var legacyParametersField = fullControllerType.GetField("parameters", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.IsNotNull(legacyParametersField, "Expected VRCFury FullController parameters field.");
                var guidParams = Activator.CreateInstance(legacyParametersField.FieldType);
                SetField(guidParams, "objRef", parameters);
                legacyParametersField.SetValue(fullController, guidParams);
            }

            var globalsField = fullControllerType.GetField("globalParams", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(globalsField, "Expected VRCFury FullController.globalParams field.");

            var allNonsyncedField = fullControllerType.GetField("allNonsyncedAreGlobal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (allNonsyncedField != null)
                allNonsyncedField.SetValue(fullController, allNonsyncedAreGlobal);

            if (globalParams != null)
            {
                if (globalsField.FieldType.IsArray)
                {
                    var array = Array.CreateInstance(typeof(string), globalParams.Length);
                    for (int i = 0; i < globalParams.Length; i++)
                        array.SetValue(globalParams[i], i);
                    globalsField.SetValue(fullController, array);
                }
                else
                {
                    var globals = (System.Collections.IList)globalsField.GetValue(fullController);
                    for (int i = 0; i < globalParams.Length; i++)
                        globals.Add(globalParams[i]);
                }
            }

            SetField(vrcFury, "content", fullController);
            return fullController;
        }

        private static Type FindRequiredType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, throwOnError: false);
                if (type != null)
                    return type;
            }

            Assert.Ignore($"VRCFury test fixture type '{fullName}' was not found in this Unity project.");
            return null;
        }

        private static void SetField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Expected field '{fieldName}' on '{target.GetType().FullName}'.");
            field.SetValue(target, value);
        }

        private static bool TrySetField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null)
                return false;
            field.SetValue(target, value);
            return true;
        }

        private static string CombineVrcFuryMenuPath(string menuPath, string name)
        {
            string cleanedMenuPath = (menuPath ?? string.Empty).Trim('/');
            string cleanedName = (name ?? string.Empty).Trim('/');
            if (string.IsNullOrEmpty(cleanedMenuPath))
                return cleanedName;
            if (string.IsNullOrEmpty(cleanedName))
                return cleanedMenuPath;
            return $"{cleanedMenuPath}/{cleanedName}";
        }

        private static object GetField(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Expected field '{fieldName}' on '{target.GetType().FullName}'.");
            return field.GetValue(target);
        }

        private static bool FullControllerGlobalParamsContains(object fullController, string parameterName)
        {
            var globals = GetField(fullController, "globalParams") as System.Collections.IEnumerable;
            Assert.IsNotNull(globals, "Expected VRCFury FullController.globalParams to be enumerable.");

            foreach (var item in globals)
            {
                if (string.Equals(item as string, parameterName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static bool ReadBoolField(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Expected field '{fieldName}' on '{target.GetType().FullName}'.");
            return (bool)field.GetValue(target);
        }

        private static string ReadStringField(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Expected field '{fieldName}' on '{target.GetType().FullName}'.");
            return (string)field.GetValue(target);
        }
    }
}
