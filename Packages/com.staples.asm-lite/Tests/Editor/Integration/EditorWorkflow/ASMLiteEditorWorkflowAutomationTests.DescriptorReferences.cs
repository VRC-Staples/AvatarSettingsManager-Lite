using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using ASMLite.Editor;

namespace ASMLite.Tests.Editor
{
    public partial class ASMLiteEditorWorkflowAutomationTests
    {
        private static void ResetDescriptorToDefaultGeneratedAssetReferences(VRC.SDK3.Avatars.Components.VRCAvatarDescriptor avatar)
        {
            Assert.IsNotNull(avatar, "Default-reference regression setup requires a valid avatar descriptor.");
            var layers = avatar.baseAnimationLayers;
            if (layers == null || layers.Length < 5)
                layers = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[5];

            layers[4] = new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer
            {
                type = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX,
                isDefault = true,
                isEnabled = true,
                animatorController = null
            };
            avatar.baseAnimationLayers = layers;
            avatar.expressionParameters = AssetDatabase.LoadAssetAtPath<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters>(ASMLiteAssetPaths.ExprParams);
            avatar.expressionsMenu = AssetDatabase.LoadAssetAtPath<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu>(ASMLiteAssetPaths.Menu);
            Assert.IsNotNull(avatar.expressionParameters,
                "Default-reference regression setup expected package-generated expression parameters to exist.");
            Assert.IsNotNull(avatar.expressionsMenu,
                "Default-reference regression setup expected package-generated expressions menu to exist.");
            EditorUtility.SetDirty(avatar);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void AssertDescriptorGeneratedReferencesUnderPrefix(
            VRC.SDK3.Avatars.Components.VRCAvatarDescriptor avatar,
            string expectedPrefix,
            string assertionMessage)
        {
            Assert.IsNotNull(avatar, assertionMessage + " Expected a valid avatar descriptor.");
            AssertAssetPathUnderPrefix(AssetDatabase.GetAssetPath(avatar.expressionParameters), expectedPrefix,
                assertionMessage + " Expression parameters were not retargeted.");
            AssertAssetPathUnderPrefix(AssetDatabase.GetAssetPath(avatar.expressionsMenu), expectedPrefix,
                assertionMessage + " Expressions menu was not retargeted.");

            var fxLayer = avatar.baseAnimationLayers.FirstOrDefault(layer =>
                layer.type == VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX);
            AssertAssetPathUnderPrefix(AssetDatabase.GetAssetPath(fxLayer.animatorController), expectedPrefix,
                assertionMessage + " FX controller was not retargeted.");
        }

        private static void AssertAssetPathUnderPrefix(string assetPath, string expectedPrefix, string assertionMessage)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(assetPath),
                assertionMessage + " Expected a populated asset path.");
            Assert.IsTrue(assetPath.Replace('\\', '/').StartsWith(expectedPrefix.TrimEnd('/') + "/", StringComparison.Ordinal),
                assertionMessage + $" Expected '{assetPath}' under '{expectedPrefix}'.");
        }
    }
}
