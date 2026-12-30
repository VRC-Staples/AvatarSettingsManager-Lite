#!/usr/bin/env python3
"""Tests for Tools/ci/test-suites/validate-suites.py."""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[4]
VALIDATOR = REPO_ROOT / "Tools/ci/test-suites/validate-suites.py"


SMOKE_PROTOCOL_FILES = [
    "ASMLiteSmokeProtocolTests.cs",
    "ASMLiteSmokeCatalogTests.cs",
    "ASMLiteSmokeAtomicIoTests.cs",
    "ASMLiteSmokeArtifactPathsTests.cs",
]

SMOKE_OVERLAY_HOST_FILES = [
    "ASMLiteSmokeOverlayHostTests.cs",
    "ASMLiteSmokeSetupFixtureServiceTests.cs",
]


def batch_runs() -> dict[str, object]:
    return {
        "runs": [
            {
                "name": "editmode-contract",
                "resultFile": "editmode-contract-results.xml",
                "filters": [{"testNames": ["ASMLite.Tests.Editor.ContractTests.ContractMethod"]}],
            },
            {
                "name": "editmode-core",
                "resultFile": "editmode-core-results.xml",
                "filters": [{"groupNames": ["^ASMLite\\.Tests\\.Editor\\.CoreTests(?:\\.|$)"]}],
            },
            {
                "name": "editmode-integration",
                "resultFile": "editmode-integration-results.xml",
                "categoryNames": ["Integration"],
            },
            {
                "name": "editmode-smoke-protocol",
                "resultFile": "editmode-smoke-protocol-results.xml",
                "filters": [{"groupNames": class_selectors(SMOKE_PROTOCOL_FILES)}],
            },
            {
                "name": "editmode-smoke-overlay-host",
                "resultFile": "editmode-smoke-overlay-host-results.xml",
                "filters": [{"groupNames": class_selectors(SMOKE_OVERLAY_HOST_FILES)}],
            },
        ]
    }


def class_selectors(file_names: list[str]) -> list[str]:
    return [f"^ASMLite\\.Tests\\.Editor\\.{Path(file_name).stem}(?:\\.|$)" for file_name in file_names]


def suites_document() -> dict[str, object]:
    runs_by_name = {run["name"]: run for run in batch_runs()["runs"]}  # type: ignore[index]
    return {
        "schemaVersion": 1,
        "defaultCiGroups": [
            "contract",
            "core-headless",
            "integration-headless",
            "smoke-protocol-headless",
            "smoke-overlay-host-headless",
        ],
        "groups": [
            {
                "id": "contract",
                "defaultCi": True,
                "headless": "yes",
                "batchRun": runs_by_name["editmode-contract"],
            },
            {
                "id": "core-headless",
                "defaultCi": True,
                "headless": "yes",
                "batchRun": runs_by_name["editmode-core"],
            },
            {
                "id": "integration-headless",
                "defaultCi": True,
                "headless": "review",
                "batchRun": runs_by_name["editmode-integration"],
            },
            {
                "id": "smoke-protocol-headless",
                "defaultCi": True,
                "headless": "yes",
                "testFiles": SMOKE_PROTOCOL_FILES,
                "batchRun": runs_by_name["editmode-smoke-protocol"],
            },
            {
                "id": "smoke-overlay-host-headless",
                "defaultCi": True,
                "headless": "yes",
                "testFiles": SMOKE_OVERLAY_HOST_FILES,
                "batchRun": runs_by_name["editmode-smoke-overlay-host"],
            },
            {
                "id": "playmode-headless-review",
                "defaultCi": False,
                "headless": "review",
                "testFiles": ["ASMLiteAv3SaveLoadRuntimeTests.cs", "ASMLiteAv3SaveLoadManualTests.cs"],
                "smokeCatalogSuiteIds": ["playmode-runtime-validation", "playmode-save-load-av3"],
            },
            {
                "id": "visible-manual",
                "defaultCi": False,
                "headless": "no",
                "testFiles": ["ASMLiteVisibleEditorSmokeTests.cs"],
                "smokeCatalogPath": "Tools/ci/smoke/suite-catalog.json",
                "smokeCatalogSuiteIds": ["asm-lite-readiness-check", "setup-scene-avatar"],
            },
        ],
    }


class ValidateSuitesTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        (self.root / "Tools/ci/test-suites").mkdir(parents=True)
        (self.root / "Tools/ci/smoke").mkdir(parents=True)
        self.suites_path = self.root / "Tools/ci/test-suites/suites.json"
        self.catalog_path = self.root / "Tools/ci/smoke/suite-catalog.json"
        self.write_json(self.suites_path, suites_document())
        self.write_json(
            self.catalog_path,
            {
                "catalogVersion": 1,
                "protocolVersion": "1.0.0",
                "groups": [
                    {
                        "groupId": "preflight",
                        "suites": [{"suiteId": "asm-lite-readiness-check", "requiresPlayMode": False}],
                    },
                    {
                        "groupId": "editor-window",
                        "suites": [{"suiteId": "setup-scene-avatar", "requiresPlayMode": False}],
                    },
                    {
                        "groupId": "playmode-runtime",
                        "suites": [
                            {"suiteId": "playmode-runtime-validation", "requiresPlayMode": True},
                            {"suiteId": "playmode-save-load-av3", "requiresPlayMode": True},
                        ],
                    },
                ],
            },
        )

    def write_json(self, path: Path, document: dict[str, object]) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(document, indent=2) + "\n", encoding="utf-8")

    def run_validator(self) -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            [
                sys.executable,
                str(VALIDATOR),
                "--repo-root",
                str(self.root),
                "--suites",
                str(self.suites_path),
                "--smoke-catalog",
                str(self.catalog_path),
            ],
            cwd=REPO_ROOT,
            capture_output=True,
            text=True,
            check=False,
        )

    def write_headless_test(self, attributes: str = '[Category("Headless")]') -> None:
        source = self.root / "Packages/com.staples.asm-lite/Tests/Editor/CoreTests.cs"
        source.parent.mkdir(parents=True, exist_ok=True)
        source.write_text(
            'namespace ASMLite.Tests.Editor\n{\n'
            + attributes + '\npublic class ASMLiteSharedResetBuildTests\n{\n'
            + '[Test]\npublic void CoveredMethod() {}\n}\n}\n',
            encoding="utf-8",
        )

    def test_fails_when_headless_method_matches_no_default_selector(self) -> None:
        self.write_headless_test()
        document = suites_document()
        document["groups"][1]["batchRun"]["filters"] = [{"groupNames": ["^OtherClass$"]}]  # type: ignore[index]
        self.write_json(self.suites_path, document)

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("default CI method matches no selector", result.stderr)
        self.assertIn("ASMLite.Tests.Editor.ASMLiteSharedResetBuildTests.CoveredMethod", result.stderr)

    def test_accepts_headless_method_selected_by_class_method_or_category(self) -> None:
        self.write_headless_test()
        for selector in (
            {"groupNames": ["^ASMLite\\.Tests\\.Editor\\.ASMLiteSharedResetBuildTests(?:\\.|$)"]},
            {"testNames": ["ASMLite.Tests.Editor.ASMLiteSharedResetBuildTests.CoveredMethod"]},
            {"categoryNames": ["Headless"]},
        ):
            with self.subTest(selector=selector):
                document = suites_document()
                document["groups"][1]["batchRun"]["filters"] = [selector]  # type: ignore[index]
                self.write_json(self.suites_path, document)
                result = self.run_validator()
                self.assertEqual(result.returncode, 0, msg=result.stderr)

    def test_requires_all_fields_in_one_filter_to_match(self) -> None:
        self.write_headless_test()
        document = suites_document()
        document["groups"][1]["batchRun"]["filters"] = [  # type: ignore[index]
            {"groupNames": ["ASMLiteSharedResetBuildTests"], "categoryNames": ["WrongCategory"]},
        ]
        self.write_json(self.suites_path, document)
        result = self.run_validator()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("default CI method matches no selector", result.stderr)

    def test_preserves_deliberate_manual_graphics_and_explicit_exclusions(self) -> None:
        for attributes in (
            '[Category("Headless")]\n[Category("Manual")]',
            '[Category("Integration")]\n[Category("GraphicsRequired")]',
            '[Category("Headless")]\n[Explicit]',
        ):
            with self.subTest(attributes=attributes):
                self.write_headless_test(attributes)
                document = suites_document()
                document["groups"][1]["batchRun"]["filters"] = [{"groupNames": ["OtherClass"]}]  # type: ignore[index]
                self.write_json(self.suites_path, document)
                result = self.run_validator()
                self.assertEqual(result.returncode, 0, msg=result.stderr)

    def test_requires_portable_snapshot_and_publisher_methods_in_exactly_one_run(self) -> None:
        source_dir = self.root / "Packages/com.staples.asm-lite/Tests/Editor"
        source_dir.mkdir(parents=True)
        namespace = "ASMLite.Tests.Editor"
        snapshot = "ASMLitePackageGeneratedOutputSnapshotTests"
        publisher = "ASMLiteSmokePresentationPublisherTests"
        snapshot_method = "Restore_InterruptedReplacement_RetainsBothRecoveryStates"
        portable_methods = (
            "Publication_FailedFirstWriteIsNotRecordedAsPublished",
            "Publication_UnchangedStateKeepsSuccessfulDocumentAndTimestamp",
        )
        windows_method = "Publication_FailedPromotionRetainsPreviousDocumentAndRetriesSameState"
        (source_dir / f"{snapshot}.cs").write_text(
            f'namespace {namespace}\n{{\n[Category("Headless")]\npublic class {snapshot}\n{{\n'
            f'[TestCase(false)]\n[TestCase(true)]\npublic void {snapshot_method}(bool failRollback) {{}}\n'
            '}\n}\n',
            encoding="utf-8",
        )
        (source_dir / f"{publisher}.cs").write_text(
            f'namespace {namespace}\n{{\n[Category("Smoke")]\n[Category("Headless")]\npublic class {publisher}\n{{\n'
            + "".join(f'[Test]\npublic void {method}() {{}}\n' for method in (*portable_methods, windows_method))
            + '}\n}\n',
            encoding="utf-8",
        )

        portable_names = [f"{namespace}.{publisher}.{method}" for method in portable_methods]
        snapshot_selector = {"groupNames": class_selectors([f"{snapshot}.cs"])}
        portable_selector = {"testNames": portable_names}
        missing = "default CI method matches no selector"
        windows = "Windows-only method selected by default CI"
        cases = (
            ("portable methods only", snapshot_selector, portable_selector, {}, None),
            ("snapshot omitted", {}, portable_selector, {}, (missing, snapshot_method)),
            ("publisher method omitted", snapshot_selector, {"testNames": portable_names[:1]}, {},
             (missing, portable_methods[1])),
            ("publisher fixture selected", snapshot_selector, {"groupNames": class_selectors([f"{publisher}.cs"])}, {},
             (windows, windows_method)),
            ("publisher category selected", snapshot_selector, {"categoryNames": ["Smoke"]}, {},
             (windows, windows_method)),
            ("duplicate across runs", snapshot_selector, portable_selector, {"testNames": portable_names[:1]},
             ("default CI method matches multiple runs", portable_methods[0])),
            ("unfiltered run", snapshot_selector, portable_selector, {"allowEmptySelection": True},
             (windows, windows_method)),
        )
        for label, core_selector, smoke_selector, integration_overrides, expected in cases:
            with self.subTest(label=label):
                document = suites_document()
                groups = document["groups"]
                if core_selector:
                    groups[1]["batchRun"]["filters"].append(core_selector)
                groups[3]["batchRun"]["filters"].append(smoke_selector)
                if integration_overrides:
                    integration = groups[2]["batchRun"]
                    del integration["categoryNames"]
                    integration.update(integration_overrides)
                self.write_json(self.suites_path, document)

                result = self.run_validator()

                if expected is None:
                    self.assertEqual(result.returncode, 0, msg=result.stderr)
                else:
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn(f"{expected[0]}: {namespace}.", result.stderr)
                    self.assertIn(expected[1], result.stderr)

    def test_fails_when_smoke_catalog_contains_coded_prefix(self) -> None:
        catalog = {
            "catalogVersion": 1,
            "protocolVersion": "1.0.0",
            "groups": [
                {
                    "groupId": "preflight",
                    "suites": [
                        {
                            "suiteId": "asm-lite-readiness-check",
                            "requiresPlayMode": False,
                            "cases": [{"caseId": "P" + "01-install-path-disabled"}],
                        }
                    ],
                },
                {
                    "groupId": "editor-window",
                    "suites": [{"suiteId": "setup-scene-avatar", "requiresPlayMode": False}],
                },
                {
                    "groupId": "playmode-runtime",
                    "suites": [
                        {"suiteId": "playmode-runtime-validation", "requiresPlayMode": True},
                        {"suiteId": "playmode-save-load-av3", "requiresPlayMode": True},
                    ],
                },
            ],
        }
        self.write_json(self.catalog_path, catalog)

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("smoke suite catalog coded prefix", result.stderr)
        self.assertIn("install-path-disabled", result.stderr)

    def test_fails_when_default_ci_batch_run_drops_selectors(self) -> None:
        document = suites_document()
        document["groups"][1]["batchRun"]["filters"] = []  # type: ignore[index]
        self.write_json(self.suites_path, document)

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("default CI batch run core-headless/editmode-core must declare at least one selector", result.stderr)

    def test_fails_when_default_ci_batch_run_reuses_result_file(self) -> None:
        document = suites_document()
        document["groups"][1]["batchRun"]["resultFile"] = "editmode-contract-results.xml"  # type: ignore[index]
        self.write_json(self.suites_path, document)

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("duplicate default CI batch resultFile", result.stderr)
        self.assertIn("editmode-contract-results.xml", result.stderr)

    def test_fails_when_smoke_lane_membership_drops_required_host_file(self) -> None:
        document = suites_document()
        document["groups"][4]["testFiles"] = ["ASMLiteSmokeOverlayHostTests.cs"]  # type: ignore[index]
        self.write_json(self.suites_path, document)

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("smoke-overlay-host-headless testFiles", result.stderr)
        self.assertIn("ASMLiteSmokeSetupFixtureServiceTests.cs", result.stderr)

    def test_fails_when_manual_review_group_is_in_default_ci(self) -> None:
        document = suites_document()
        document["defaultCiGroups"] = [*document["defaultCiGroups"], "visible-manual"]  # type: ignore[index]
        document["groups"][6]["defaultCi"] = True  # type: ignore[index]
        self.write_json(self.suites_path, document)

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("must be excluded from default CI", result.stderr)

    def test_fails_when_removed_editmode_batch_plan_file_exists(self) -> None:
        removed_plan_path = self.root / "Tools/ci/test-suites/editmode-batch-runs.json"
        self.write_json(removed_plan_path, batch_runs())

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("removed EditMode batch plan file must not exist", result.stderr)
        self.assertIn("Tools/ci/test-suites/editmode-batch-runs.json", result.stderr)

    def test_fails_when_code_uses_removed_editmode_batch_path(self) -> None:
        source_path = self.root / "Packages/com.staples.asm-lite/Tests/Editor/StaleBatchPathTests.cs"
        source_path.parent.mkdir(parents=True)
        source_path.write_text(
            """
            using System.IO;

            public sealed class StaleBatchPathTests
            {
                public void ReadsRemovedPath()
                {
                    string path = Path.Combine(
                        repoRoot,
                        "Tools",
                        "ci",
                        "test-suites",
                        "editmode-batch-runs.json");
                }
            }
            """,
            encoding="utf-8",
        )

        result = self.run_validator()

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("removed EditMode batch plan path reference", result.stderr)
        removed_path = "/".join(("Tools", "ci", "test-suites", "editmode-batch-runs.json"))
        self.assertIn(removed_path, result.stderr)

    def test_ignores_local_avatar_project_during_reference_scan(self) -> None:
        local_script = self.root / "Test Project/Assets/Editor/LocalOnly.cs"
        local_script.parent.mkdir(parents=True)
        local_script.write_text(
            'const string stale = "Tools/ci/test-suites/editmode-batch-runs.json";',
            encoding="utf-8",
        )
        result = self.run_validator()
        self.assertEqual(result.returncode, 0, msg=result.stderr or result.stdout)

    def test_ignores_preserved_recovery_copies_during_reference_scan(self) -> None:
        recovery_copy = self.root / ".artifacts/asm-lite-recovery/retained/LegacyReferences.cs"
        recovery_copy.parent.mkdir(parents=True)
        content = 'const string stale = "Tools/ci/test-suites/editmode-batch-runs.json";'
        recovery_copy.write_text(content, encoding="utf-8")

        result = self.run_validator()

        self.assertEqual(result.returncode, 0, msg=result.stderr or result.stdout)
        self.assertEqual(recovery_copy.read_text(encoding="utf-8"), content)


if __name__ == "__main__":
    unittest.main()
