import unittest
from unittest.mock import patch
from xml.etree.ElementTree import ParseError

from failures import read_trx_results, unfinished_assemblies


class UnfinishedAssembliesTests(unittest.TestCase):
    def test_completed_nested_run_leaves_unfinished_outer_assembly(self):
        log = (
            "Test run for /fixture/Finished.dll (net10.0)\n"
            "Test run for /fixture/Unfinished.dll (net10.0)\n"
            "Test run for /fixture/Testing.dll (net10.0)\n"
            "Passed!  - Failed:     0, Passed:     5, Skipped:     0, Total:     5, Duration: 1 s - Testing.dll (net10.0)\n"
        )

        self.assertEqual(["Unfinished.dll"], unfinished_assemblies(log, {"finished.dll"}))

    def test_nested_completion_does_not_consume_an_earlier_start_with_the_same_name(self):
        log = (
            "Test run for /fixture/Testing.dll (net10.0)\n"
            "Test run for C:\\nested\\Testing.dll (net10.0)\n"
            "Passed! - Failed: 0, Passed: 5, Skipped: 0, Total: 5 - testing.dll\n"
        )

        self.assertEqual(["Testing.dll"], unfinished_assemblies(log, set()))

    def test_completion_before_a_start_does_not_match_it(self):
        log = (
            "Passed! - Failed: 0, Passed: 5, Skipped: 0, Total: 5 - Testing.dll\n"
            "Test run for /fixture/Testing.dll (net10.0)\n"
        )

        self.assertEqual(["Testing.dll"], unfinished_assemblies(log, set()))


class ReadTrxResultsTests(unittest.TestCase):
    def test_bad_file_does_not_discard_reports_before_or_after_it(self):
        first = {"assembly": "A.dll"}
        last = {"assembly": "C.dll"}
        paths = ["trx/A.trx", "trx/B.trx", "trx/C.trx"]

        with patch("failures.read_trx", side_effect=[first, ParseError("unclosed token"), last]):
            runs, unreadable = read_trx_results(paths)

        self.assertEqual([first, last], runs)
        self.assertEqual([("trx/B.trx", "unclosed token")], unreadable)


def tier_1():
    loader = unittest.defaultTestLoader
    return unittest.TestSuite(
        loader.loadTestsFromTestCase(case) for case in (UnfinishedAssembliesTests, ReadTrxResultsTests)
    )
