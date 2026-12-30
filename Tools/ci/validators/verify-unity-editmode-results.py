#!/usr/bin/env python3
"""Verify Unity EditMode NUnit XML and classify known teardown-only exits."""

from __future__ import annotations

import argparse
import shutil
import sys
import xml.etree.ElementTree as ET
from pathlib import Path


TEARDOWN_WARNING_MARKERS = (
    "Assertion failed on expression: 'm_ErrorCode == MDB_MAP_FULL || !HasAbortingErrors()'",
    "Assertion failed on expression: \"m_ErrorCode == MDB_MAP_FULL || !HasAbortingErrors()\"",
)

PRODUCT_FAILURE_MARKERS = (
    "Aborting batchmode due to failure",
    "Scripts have compiler errors",
    "error CS",
    "Unhandled managed exception",
    "Test run failed",
    "Cancelling DisplayDialog",
)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Verify Unity EditMode NUnit XML and handle teardown-only Unity exits."
    )
    parser.add_argument("--unity-exit-code", required=True, type=int)
    parser.add_argument("--run-dir", required=True, type=Path,
                        help="Fresh directory allocated before this Unity invocation, containing results.xml and unity.log.")
    parser.add_argument("--publish-results", required=True, type=Path, help="Destination for this run's NUnit report.")
    parser.add_argument("--publish-log", required=True, type=Path, help="Destination for this run's editor log.")
    parser.add_argument(
        "--forbid-skipped-tests",
        action="store_true",
        help="Fail when NUnit XML reports skipped tests or skipped test cases.",
    )
    parser.add_argument(
        "--forbid-inconclusive-tests",
        action="store_true",
        help="Fail when NUnit XML reports inconclusive tests or test cases.",
    )
    return parser.parse_args()


def load_nunit_xml(path: Path) -> ET.Element:
    if not path.is_file():
        raise RuntimeError(f"Missing NUnit XML: {path}")
    try:
        return ET.parse(path).getroot()
    except ET.ParseError as exc:
        raise RuntimeError(f"Malformed NUnit XML '{path}': {exc}") from exc
    except OSError as exc:
        raise RuntimeError(f"Failed reading NUnit XML '{path}': {exc}") from exc


def int_attr(node: ET.Element, name: str) -> int | None:
    raw = node.get(name)
    if raw is None:
        return None
    try:
        count = int(raw)
    except ValueError as exc:
        raise RuntimeError(f"NUnit XML has non-integer {name} value: {raw!r}") from exc
    if count < 0:
        raise RuntimeError(f"NUnit XML has negative {name} value: {count}")
    return count


def test_case_names_with_result(root: ET.Element, result_name: str) -> list[str]:
    names: list[str] = []
    expected = result_name.lower()
    for case in root.iter("test-case"):
        result = (case.get("result") or "").lower()
        label = (case.get("label") or "").lower()
        if result == expected or label == expected:
            names.append(case.get("fullname") or case.get("name") or "<unnamed test-case>")
    return names


def failed_test_names(root: ET.Element) -> list[str]:
    return test_case_names_with_result(root, "failed")


def format_case_details(names: list[str]) -> str:
    if not names:
        return ""
    details = ": " + ", ".join(names[:20])
    if len(names) > 20:
        details += f", ... ({len(names)} total cases)"
    return details


def validate_passing_nunit_xml(
    root: ET.Element,
    *,
    forbid_skipped_tests: bool = False,
    forbid_inconclusive_tests: bool = False,
) -> tuple[int, int]:
    if root.tag != "test-run":
        raise RuntimeError(f"NUnit XML expected a <test-run> root, got <{root.tag}>")

    reported_total = int_attr(root, "total")
    testcasecount = int_attr(root, "testcasecount")
    total = reported_total if reported_total is not None else (testcasecount or 0)
    counts = {
        name: int_attr(root, name)
        for name in ("passed", "failed", "skipped", "inconclusive")
    }
    failed = counts["failed"] or 0
    skipped = counts["skipped"] or 0
    inconclusive = counts["inconclusive"] or 0
    result = root.get("result", "")
    failed_names = failed_test_names(root)

    if total <= 0:
        raise RuntimeError("NUnit XML reports zero selected tests")
    if failed > 0 or failed_names or result.lower() == "failed":
        raise RuntimeError(
            f"NUnit XML reports failed tests (failed={failed})"
            f"{format_case_details(failed_names)}"
        )
    if result and result.lower() != "passed":
        raise RuntimeError(f"NUnit XML result is not passing: {result}")
    if forbid_skipped_tests:
        skipped_names = test_case_names_with_result(root, "skipped")
        if skipped > 0 or skipped_names:
            raise RuntimeError(
                f"NUnit XML reports skipped tests (skipped={skipped})"
                f"{format_case_details(skipped_names)}"
            )
    if forbid_inconclusive_tests:
        inconclusive_names = test_case_names_with_result(root, "inconclusive")
        if inconclusive > 0 or inconclusive_names:
            raise RuntimeError(
                f"NUnit XML reports inconclusive tests (inconclusive={inconclusive})"
                f"{format_case_details(inconclusive_names)}"
            )

    for suite in root.iter("test-suite"):
        outcome = (suite.get("result") or "").lower()
        for name, forbidden in (("failed", True), ("skipped", forbid_skipped_tests),
                                ("inconclusive", forbid_inconclusive_tests)):
            if forbidden and (outcome == name or int_attr(suite, name)):
                raise RuntimeError(f"NUnit XML reports {name} suite: {suite.get('name', '<unnamed>')}")

    case_counts = dict.fromkeys(counts, 0)
    for case in root.iter("test-case"):
        outcome = (case.get("result") or "").lower()
        if outcome == "passed" or outcome not in case_counts:
            label = (case.get("label") or "").lower()
            if label in ("failed", "skipped", "inconclusive"):
                outcome = label
        if outcome not in case_counts:
            raise RuntimeError(f"NUnit XML has an unrecognized test-case outcome: {outcome!r}")
        case_counts[outcome] += 1

    # Case details may be omitted; where present, they set a lower bound.
    outcome_total = 0
    for name, count in counts.items():
        observed = case_counts[name]
        if count is not None and count < observed:
            raise RuntimeError(
                f"NUnit XML has inconsistent {name} count: {count} for {observed} reported cases"
            )
        outcome_total += observed if count is None else count
    passed = counts["passed"]
    if (case_counts["passed"] if passed is None else passed) == 0:
        raise RuntimeError("NUnit XML reports no passing tests")
    if outcome_total != total:
        raise RuntimeError(
            f"NUnit XML has inconsistent outcome counts: {outcome_total} outcomes for total {total}"
        )
    return total, failed


def read_log(path: Path) -> str:
    try:
        return path.read_text(encoding="utf-8", errors="replace")
    except FileNotFoundError:
        return ""
    except OSError as exc:
        raise RuntimeError(f"Failed reading Unity log '{path}': {exc}") from exc


def is_known_teardown_warning(exit_code: int, log_text: str) -> bool:
    if exit_code != 133:
        return False
    if not any(marker in log_text for marker in TEARDOWN_WARNING_MARKERS):
        return False
    return not any(marker in log_text for marker in PRODUCT_FAILURE_MARKERS)


def verify(args: argparse.Namespace, results: Path, log: Path) -> int:
    try:
        root = load_nunit_xml(results)
        total, failed = validate_passing_nunit_xml(
            root,
            forbid_skipped_tests=args.forbid_skipped_tests,
            forbid_inconclusive_tests=args.forbid_inconclusive_tests,
        )
        if args.unity_exit_code == 0:
            print(
                f"unity-editmode-results-ok: total={total} failed={failed} results={args.publish_results}"
            )
            return 0

        log_text = read_log(log)
        if is_known_teardown_warning(args.unity_exit_code, log_text):
            print(
                "::warning::unity-teardown-warning: "
                f"Unity exited {args.unity_exit_code} after writing passing NUnit XML; "
                f"total={total} failed={failed} results={args.publish_results} log={args.publish_log}"
            )
            return 0

        print(
            f"error: Unity exited {args.unity_exit_code} and did not match a known teardown-only warning. "
            f"Passing NUnit XML exists at {args.publish_results}; inspect log {args.publish_log}.",
            file=sys.stderr,
        )
        return args.unity_exit_code if 0 < args.unity_exit_code < 128 else 1
    except RuntimeError as exc:
        print(f"error: {exc}", file=sys.stderr)
        if args.unity_exit_code and args.unity_exit_code < 128:
            return args.unity_exit_code
        return 1


def main() -> int:
    args = parse_args()
    # The runners reserve this directory exclusively before launch. Never read
    # a published alias, even if Unity exits without producing one of the files.
    results = args.run_dir / "results.xml"
    log = args.run_dir / "unity.log"
    try:
        if results.is_symlink() or log.is_symlink() or args.run_dir.is_symlink():
            raise RuntimeError("Unity run artifacts must not be symbolic links")
        if args.publish_log.resolve() == args.publish_results.resolve():
            raise RuntimeError("Unity log and report destinations must be distinct")
        status = verify(args, results, log)
        # Publish failures too, so an operator can inspect what actually ran.
        for source, target in ((log, args.publish_log), (results, args.publish_results)):
            if source.is_file():
                if target.is_dir() or target.is_symlink():
                    raise RuntimeError(f"Invalid Unity artifact destination: {target}")
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.move(source, target)
                print(f"Published Unity artifact: {target}")
        if not any(args.run_dir.iterdir()):
            args.run_dir.rmdir()
        return status
    except (OSError, RuntimeError) as exc:
        print(f"error: Could not collect Unity run artifacts: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
