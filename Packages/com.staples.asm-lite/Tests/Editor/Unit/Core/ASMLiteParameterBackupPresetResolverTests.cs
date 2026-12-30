using System;
using NUnit.Framework;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    public class ASMLiteParameterBackupPresetResolverTests
    {
        [Test]
        public void StablePresetIds_ResolveAgainstVisibleBackupOptions()
        {
            string[] visibleOptions =
            {
                "Fixture/ParamC",
                "Fixture/ParamA",
                "Fixture//ParamA",
                "Fixture/ParamB",
            };

            CollectionAssert.AreEqual(
                Array.Empty<string>(),
                ASMLite.Editor.ASMLiteParameterBackupPresetResolver.ResolvePresetExcludedNames(
                    ASMLite.Editor.ASMLiteParameterBackupPresetResolver.NoneExcludedPresetId,
                    visibleOptions));
            CollectionAssert.AreEqual(
                new[] { "Fixture//ParamA" },
                ASMLite.Editor.ASMLiteParameterBackupPresetResolver.ResolvePresetExcludedNames(
                    ASMLite.Editor.ASMLiteParameterBackupPresetResolver.SingleVisiblePresetId,
                    visibleOptions));
            CollectionAssert.AreEqual(
                new[] { "Fixture//ParamA", "Fixture/ParamA" },
                ASMLite.Editor.ASMLiteParameterBackupPresetResolver.ResolvePresetExcludedNames(
                    ASMLite.Editor.ASMLiteParameterBackupPresetResolver.FirstTwoVisiblePresetId,
                    visibleOptions));
        }

        [Test]
        public void ExactVisibleNames_NormalizeBeforeCompare_AndPreserveFirstSeenOrderForSnapshotStorage()
        {
            string[] visibleOptions =
            {
                "Fixture/ParamB",
                "Fixture/ParamC",
                "Fixture/ParamA",
                "Fixture//ParamA",
                "Fixture//ParamD",
            };

            string[] resolved = ASMLite.Editor.ASMLiteParameterBackupPresetResolver.ResolveExactExcludedNames(
                new[] { " Fixture\\ParamC ", "Fixture//ParamA", "Fixture/ParamA", "Fixture//ParamB", "Fixture/ ParamD /", "Fixture/ParamD" },
                visibleOptions);

            CollectionAssert.AreEqual(
                new[] { "Fixture/ParamC", "Fixture//ParamA", "Fixture/ParamA", "Fixture/ParamB", "Fixture//ParamD" },
                resolved,
                "Exact keys take precedence; a unique friendly match returns the actual key in first-seen order.");

            bool ok = ASMLite.Editor.ASMLiteParameterBackupPresetResolver.TryResolveExactExcludedNames(
                new[] { "Fixture/ParamC", " Fixture\\ParamA " },
                visibleOptions,
                out var excluded,
                out string errorMessage);
            Assert.IsFalse(ok, "A friendly spelling shared by two exact keys must not select either.");
            CollectionAssert.IsEmpty(excluded, "An ambiguous request must not apply partial exclusions.");
            StringAssert.Contains("ambiguous visible parameter backup option", errorMessage);

            ok = ASMLite.Editor.ASMLiteParameterBackupPresetResolver.TryResolveExactExcludedNames(
                new[] { "Fixture/ParamC", "Fixture/Missing" },
                visibleOptions,
                out excluded,
                out errorMessage);
            Assert.IsFalse(ok, "An unknown name must not apply partial exclusions.");
            CollectionAssert.IsEmpty(excluded);
            StringAssert.Contains("Fixture/Missing", errorMessage);
        }

        [Test]
        public void UnknownPresetId_FailsReadably()
        {
            bool ok = ASMLite.Editor.ASMLiteParameterBackupPresetResolver.TryResolvePresetExcludedNames(
                "sideways",
                new[] { "Fixture/ParamA" },
                out var excluded,
                out string errorMessage);

            Assert.IsFalse(ok);
            CollectionAssert.AreEqual(Array.Empty<string>(), excluded);
            StringAssert.Contains("Unknown parameter backup preset ID 'sideways'", errorMessage);
            StringAssert.Contains(ASMLite.Editor.ASMLiteParameterBackupPresetResolver.NoneExcludedPresetId, errorMessage);
            StringAssert.Contains(ASMLite.Editor.ASMLiteParameterBackupPresetResolver.SingleVisiblePresetId, errorMessage);
            StringAssert.Contains(ASMLite.Editor.ASMLiteParameterBackupPresetResolver.FirstTwoVisiblePresetId, errorMessage);
        }

        [Test]
        public void PresetMissingFromVisibleOptions_FailsReadably()
        {
            bool ok = ASMLite.Editor.ASMLiteParameterBackupPresetResolver.TryResolvePresetExcludedNames(
                ASMLite.Editor.ASMLiteParameterBackupPresetResolver.FirstTwoVisiblePresetId,
                new[] { "Fixture/ParamA" },
                out var excluded,
                out string errorMessage);

            Assert.IsFalse(ok);
            CollectionAssert.AreEqual(Array.Empty<string>(), excluded);
            StringAssert.Contains("parameter backup preset ID 'first-two-visible'", errorMessage);
            StringAssert.Contains("requires at least 2 visible parameter backup option", errorMessage);
        }

    }
}
