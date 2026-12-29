#!/usr/bin/env python3
"""Tests for Unity EditMode result verification."""

from __future__ import annotations

import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[4]
VERIFIER = REPO_ROOT / "Tools/ci/validators/verify-unity-editmode-results.py"


PASSING_XML = """<?xml version=\"1.0\" encoding=\"utf-8\"?>
<test-run result=\"Passed\" total=\"3\" passed=\"3\" failed=\"0\" skipped=\"0\">
  <test-suite type=\"Assembly\" result=\"Passed\" total=\"3\" passed=\"3\" failed=\"0\" />
</test-run>
"""


FAILING_XML = """<?xml version=\"1.0\" encoding=\"utf-8\"?>
<test-run result=\"Failed\" total=\"3\" passed=\"2\" failed=\"1\" skipped=\"0\">
  <test-case fullname=\"Example.FailingTest\" result=\"Failed\" />
</test-run>
"""


TEARDOWN_LOG = """
Passed all tests
Assertion failed on expression: 'm_ErrorCode == MDB_MAP_FULL || !HasAbortingErrors()'
Receiving unhandled NULL exception
"""


SKIPPED_XML = """<?xml version=\"1.0\" encoding=\"utf-8\"?>
<test-run result=\"Passed\" total=\"2\" passed=\"1\" failed=\"0\" skipped=\"1\">
  <test-case fullname=\"Example.SkippedTest\" result=\"Skipped\" />
</test-run>
"""


INCONCLUSIVE_XML = """<?xml version=\"1.0\" encoding=\"utf-8\"?>
<test-run result=\"Passed\" total=\"2\" passed=\"1\" failed=\"0\" inconclusive=\"1\">
  <test-case fullname=\"Example.InconclusiveTest\" result=\"Inconclusive\" />
</test-run>
"""


class VerifyUnityEditmodeResultsTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.run_dir = self.root / "run"
        self.results = self.root / "editmode-results.xml"
        self.log = self.root / "editmode.log"
        self.log_content = "Unity completed normally\n"

    def write_results(self, content: str) -> None:
        self.run_dir.mkdir(exist_ok=True)
        (self.run_dir / "results.xml").write_text(content, encoding="utf-8")

    def run_verifier(
        self,
        exit_code: int,
        *extra_args: str,
    ) -> subprocess.CompletedProcess[str]:
        self.run_dir.mkdir(exist_ok=True)
        if self.log_content is not None:
            (self.run_dir / "unity.log").write_text(self.log_content, encoding="utf-8")
        return subprocess.run(
            [
                sys.executable,
                str(VERIFIER),
                "--unity-exit-code",
                str(exit_code),
                "--run-dir",
                str(self.run_dir),
                "--publish-results",
                str(self.results),
                "--publish-log",
                str(self.log),
                *extra_args,
            ],
            cwd=REPO_ROOT,
            capture_output=True,
            text=True,
            check=False,
        )

    def test_accepts_zero_exit_with_passing_nunit_xml(self) -> None:
        self.write_results(PASSING_XML)

        result = self.run_verifier(0)

        self.assertEqual(result.returncode, 0, msg=result.stderr or result.stdout)
        self.assertIn("unity-editmode-results-ok", result.stdout)

    def test_accepts_passing_case_without_summary_pass_count(self) -> None:
        self.write_results(
            '<test-run testcasecount="1"><test-suite type="Assembly">'
            '<test-case fullname="Example.PassingTest" result="Passed"/>'
            "</test-suite></test-run>"
        )

        result = self.run_verifier(0, "--forbid-skipped-tests", "--forbid-inconclusive-tests")

        self.assertEqual(result.returncode, 0, msg=result.stderr or result.stdout)
        self.assertIn("total=1 failed=0", result.stdout)

    def test_rejects_xml_without_a_passing_test(self) -> None:
        self.log_content = TEARDOWN_LOG
        for content in (
            '<test-run total="1"/>',
            '<test-run result="Passed" total="1"/>',
            '<test-run result="Passed" total="1" passed="0" failed="0"/>',
        ):
            for exit_code in (0, 133):
                with self.subTest(content=content, exit_code=exit_code):
                    self.write_results(content)

                    result = self.run_verifier(
                        exit_code, "--forbid-skipped-tests", "--forbid-inconclusive-tests"
                    )

                    self.assertEqual(result.returncode, 1)
                    self.assertIn("NUnit XML reports no passing tests", result.stderr)

    def test_rejects_non_nunit_root_and_inconsistent_counts(self) -> None:
        for content, diagnostic in (
            ('<results total="1" passed="1"/>', "expected a <test-run> root"),
            ('<test-run total="1" passed=""/>', "non-integer passed"),
            ('<test-run total="1" passed="1" failed="-1"/>', "negative failed"),
            ('<test-run total="1" passed="2"/>', "inconsistent outcome counts"),
            (
                '<test-run total="3" passed="1" failed="0" skipped="0" inconclusive="0"/>',
                "inconsistent outcome counts",
            ),
            (
                '<test-run total="1" passed="1"><test-case result="Skipped"/></test-run>',
                "inconsistent outcome counts",
            ),
            (
                '<test-run total="1" passed="0"><test-case result="Passed"/></test-run>',
                "inconsistent passed count",
            ),
        ):
            with self.subTest(content=content):
                self.write_results(content)

                result = self.run_verifier(0)

                self.assertEqual(result.returncode, 1)
                self.assertIn(diagnostic, result.stderr)

    def test_does_not_reuse_published_evidence(self) -> None:
        self.write_results(PASSING_XML)
        self.log_content = TEARDOWN_LOG
        self.assertEqual(self.run_verifier(133).returncode, 0)
        self.assertEqual(self.results.read_text(encoding="utf-8"), PASSING_XML)
        self.assertEqual(self.log.read_text(encoding="utf-8"), TEARDOWN_LOG)

        for code in (0, 133):
            with self.subTest(code=code):
                result = self.run_verifier(code)
                self.assertEqual(result.returncode, 1)
                self.assertIn("Missing NUnit XML", result.stderr)

        self.write_results(PASSING_XML)
        self.log_content = None
        result = self.run_verifier(133)
        self.assertEqual(result.returncode, 1)
        self.assertIn("did not match", result.stderr)

    def test_rejects_incomplete_accounting_even_on_known_teardown(self) -> None:
        self.log_content = TEARDOWN_LOG
        for xml in (
            '<test-run total="2" passed="1" failed="0" skipped="0"/>',
            '<test-run testcasecount="2"><test-case result="Passed"/></test-run>',
        ):
            for code in (0, 133):
                with self.subTest(xml=xml, code=code):
                    self.write_results(xml)
                    result = self.run_verifier(code, "--forbid-skipped-tests", "--forbid-inconclusive-tests")
                    self.assertEqual(result.returncode, 1)
                    self.assertIn("inconsistent outcome counts", result.stderr)

    def test_filtered_total_with_mixed_summary_and_case_evidence(self) -> None:
        self.write_results('<test-run total="2" testcasecount="100" passed="1">'
                           '<test-case result="Skipped"/></test-run>')
        result = self.run_verifier(0)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("total=2", result.stdout)

    def test_contradictory_details_cannot_hide_behind_a_passing_summary(self) -> None:
        for detail, message in (
            ('<test-case result="Unknown"/>', "unrecognized"),
            ('<test-suite result="Failed"/>', "failed suite"),
            ('<test-suite skipped="1"/>', "skipped suite"),
            ('<test-suite inconclusive="1"/>', "inconclusive suite"),
        ):
            with self.subTest(detail=detail):
                self.write_results(f'<test-run total="1" passed="1">{detail}</test-run>')
                result = self.run_verifier(0, "--forbid-skipped-tests", "--forbid-inconclusive-tests")
                self.assertEqual(result.returncode, 1)
                self.assertIn(message, result.stderr)

    def test_fails_zero_exit_when_nunit_xml_is_missing(self) -> None:
        result = self.run_verifier(0)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Missing NUnit XML", result.stderr)

    def test_fails_zero_exit_when_nunit_xml_is_malformed(self) -> None:
        self.write_results("<test-run")

        result = self.run_verifier(0)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Malformed NUnit XML", result.stderr)

    def test_fails_when_nunit_xml_reports_failed_tests(self) -> None:
        self.write_results(FAILING_XML)

        result = self.run_verifier(0)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("NUnit XML reports failed tests", result.stderr)
        self.assertIn("Example.FailingTest", result.stderr)
        self.assertEqual(self.results.read_text(encoding="utf-8"), FAILING_XML)

    def test_converts_unity_teardown_nonzero_to_warning_when_nunit_xml_passed(self) -> None:
        self.write_results(PASSING_XML)
        self.log_content = TEARDOWN_LOG

        result = self.run_verifier(133)

        self.assertEqual(result.returncode, 0, msg=result.stderr or result.stdout)
        self.assertIn("unity-teardown-warning", result.stdout)
        self.assertIn("Unity exited 133", result.stdout)

    def test_fails_nonzero_exit_when_log_does_not_match_teardown_warning(self) -> None:
        self.write_results(PASSING_XML)
        self.log_content = "Aborting batchmode due to fatal product failure\n"

        result = self.run_verifier(1)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Unity exited 1", result.stderr)

    def test_allows_skipped_tests_by_default(self) -> None:
        self.write_results(SKIPPED_XML)

        result = self.run_verifier(0)

        self.assertEqual(result.returncode, 0, msg=result.stderr or result.stdout)

    def test_rejects_only_nonpassing_cases_without_strict_policy(self) -> None:
        for content in (
            '<test-run result="Passed" total="1" skipped="1">'
            '<test-case result="Skipped"/></test-run>',
            '<test-run total="1"><test-case result="Inconclusive"/></test-run>',
        ):
            with self.subTest(content=content):
                self.write_results(content)

                result = self.run_verifier(0)

                self.assertEqual(result.returncode, 1)
                self.assertIn("NUnit XML reports no passing tests", result.stderr)

    def test_forbid_skipped_tests_reports_skipped_case_names(self) -> None:
        self.write_results(SKIPPED_XML)

        result = self.run_verifier(0, "--forbid-skipped-tests")

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("NUnit XML reports skipped tests", result.stderr)
        self.assertIn("Example.SkippedTest", result.stderr)

    def test_forbid_inconclusive_tests_reports_inconclusive_case_names(self) -> None:
        self.write_results(INCONCLUSIVE_XML)

        result = self.run_verifier(0, "--forbid-inconclusive-tests")

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("NUnit XML reports inconclusive tests", result.stderr)
        self.assertIn("Example.InconclusiveTest", result.stderr)


if __name__ == "__main__":
    unittest.main()
