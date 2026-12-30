using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;
using VRC.SDK3.Avatars.ScriptableObjects;
using ASMLite.Editor;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    public sealed class ASMLiteLifecycleSeamTests
    {
        private AsmLiteTestContext _ctx;

        [SetUp]
        public void SetUp()
        {
            _ctx = ASMLiteTestFixtures.CreateTestAvatar();
        }

        [TearDown]
        public void TearDown()
        {
            ASMLiteTestFixtures.TearDownTestAvatar(_ctx?.AvatarGo);
            _ctx = null;
        }

        [Test]
        public void DirectDeliveryRollbackSnapshot_RestoresDescriptorAssetsAfterMutation()
        {
            ASMLiteTestFixtures.SetExpressionParams(
                _ctx,
                new VRCExpressionParameters.Parameter
                {
                    name = "ASMLite_BeforeSnapshot",
                    valueType = VRCExpressionParameters.ValueType.Bool,
                    saved = true,
                    networkSynced = true,
                });
            var originalMenu = _ctx.AvDesc.expressionsMenu;
            var originalFx = (AnimatorController)_ctx.AvDesc.baseAnimationLayers[4].animatorController;
            _ctx.AvDesc.baseAnimationLayers[2].animatorController = originalFx;

            using (var snapshot = ASMLiteDirectDeliveryRollbackSnapshot.Capture(_ctx.AvDesc))
            {
                _ctx.AvDesc.expressionParameters.parameters = new[]
                {
                    new VRCExpressionParameters.Parameter
                    {
                        name = "ASMLite_AfterMutation",
                        valueType = VRCExpressionParameters.ValueType.Int,
                        saved = true,
                        networkSynced = true,
                    },
                };
                _ctx.AvDesc.expressionsMenu = null;
                _ctx.AvDesc.baseAnimationLayers[2].animatorController = null;
                _ctx.AvDesc.baseAnimationLayers[4].animatorController = null;

                Assert.IsTrue(snapshot.TryRestore(_ctx.AvDesc, out string failureContext, out string failureRemediation),
                    $"Snapshot restore should succeed for a live avatar. context={failureContext}, remediation={failureRemediation}");
            }

            Assert.AreSame(originalMenu, _ctx.AvDesc.expressionsMenu,
                "Rollback snapshot should restore the descriptor expressions menu reference.");
            Assert.AreSame(originalFx, _ctx.AvDesc.baseAnimationLayers[2].animatorController, "Non-FX layer lost its controller.");
            Assert.AreSame(originalFx, _ctx.AvDesc.baseAnimationLayers[4].animatorController, "FX layer lost its controller.");
            Assert.AreEqual("ASMLite_BeforeSnapshot", _ctx.AvDesc.expressionParameters.parameters[0].name,
                "Rollback snapshot should restore the serialized parameter asset contents.");
        }

        [TestCase("parameters")]
        [TestCase("menu")]
        [TestCase("none")]
        public void DirectDeliveryVerification_NullLayers_RejectsPartialDelivery(string markerSource)
        {
            _ctx.AvDesc.baseAnimationLayers = null;
            if (markerSource == "parameters")
            {
                ASMLiteTestFixtures.AddExpressionParam(_ctx, ASMLiteBuilder.CtrlParam,
                    VRCExpressionParameters.ValueType.Int);
            }
            else if (markerSource == "menu")
            {
                _ctx.MenuAsset.controls.Add(new VRCExpressionsMenu.Control
                {
                    name = ASMLiteBuilder.DefaultRootControlName,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                });
            }

            bool expectedMarkers = markerSource == "parameters";
            Assert.AreEqual(expectedMarkers, ASMLiteInstallationStateService.HasAsmLiteRuntimeMarkers(_ctx.AvDesc));
            Assert.AreEqual(expectedMarkers ? ASMLiteInstallationState.Detached : ASMLiteInstallationState.NotInstalled,
                ASMLiteInstallationStateService.Resolve(_ctx.AvDesc, null));

            bool verified = ASMLiteLifecycleVerification.VerifyDirectDeliveryState(
                _ctx.Comp, _ctx.AvDesc, ASMLiteInstallationState.Detached, string.Empty,
                out string failureMessage, out string failureContext);

            Assert.IsFalse(verified, "A parameter or menu marker cannot replace the missing FX delivery.");
            StringAssert.Contains("required direct-delivery content", failureMessage);
            Assert.AreEqual(_ctx.AvatarGo.name, failureContext);
        }

        [Test]
        public void GeneratedAssetBuildTransaction_ReportsBuilderDiagnosticsWithoutThrowing()
        {
            _ctx.Comp.slotCount = 0;
            LogAssert.Expect(LogType.Error, "[ASM-Lite] slotCount must be between 1 and 8 (got 0).");

            var result = ASMLiteGeneratedAssetBuildTransaction.Execute(_ctx.Comp);

            Assert.IsFalse(result.Success,
                "Lifecycle build planning should surface builder validation failures through a focused transaction result.");
            Assert.AreEqual(-1, result.DiscoveredParamCount);
            Assert.IsNotNull(result.Diagnostic);
            Assert.AreEqual(ASMLiteDiagnosticCodes.Build.ValidationFailed, result.Diagnostic.Code);
            Assert.AreEqual("slotCount", result.ContextPath);
            StringAssert.Contains("slotCount", result.Message);
        }

        [Test]
        public void Detach_RefusesToReplaceCustomOverrideController()
        {
            var descriptor = _ctx.AvDesc;
            var overrides = new AnimatorOverrideController(descriptor.baseAnimationLayers[4].animatorController);
            try
            {
                descriptor.baseAnimationLayers[4].isDefault = false;
                descriptor.baseAnimationLayers[4].animatorController = overrides;
                var result = ASMLiteLifecycleTransactionService.ExecuteDetachToDirectDelivery(_ctx.Comp, descriptor);
                Assert.IsFalse(result.Success);
                Assert.AreEqual(ASMLiteLifecycleTransactionStage.Preflight, result.FailedStage);
                StringAssert.Contains("editable AnimatorController", result.Message);
                Assert.AreSame(overrides, descriptor.baseAnimationLayers[4].animatorController);
            }
            finally
            {
                Object.DestroyImmediate(overrides);
            }
        }
    }
}
