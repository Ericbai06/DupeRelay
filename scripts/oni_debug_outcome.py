import re
UNIT_TEST_RUN = re.compile(r"\[UnitTests\] Run (?:all|failed):")


def unit_tests_ran_in_current_process(text: str) -> bool:
    return UNIT_TEST_RUN.search(text) is not None
