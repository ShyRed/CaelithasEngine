#!/usr/bin/env python3
"""Reports a CI job's test time from its TRX files and fails the job when it is over budget.

Prints the ten slowest tests and the wall time from the first test process's start to the last one's end. Over --minutes
the job fails and names them; over 80 % of it the job warns. Without --minutes it only reports.
Budgets, their headroom and what to do about one: docs/design/running-tests.md, "The time budget".
"""

import argparse
import glob
import os
import sys
import xml.etree.ElementTree as ET
from datetime import datetime

TRX = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
WARN = 0.8


def seconds(duration):
    hours, minutes, rest = duration.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(rest)


def moment(text):
    # .NET writes seven fractional digits; Python reads at most six before 3.11.
    head, _, tail = text.partition(".")
    digits = len(tail) - len(tail.lstrip("0123456789"))
    return datetime.fromisoformat(f"{head}.{tail[:digits][:6]:0<6}{tail[digits:]}" if tail else head)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--results", default="artifacts/TestResults", help="folder of the TRX files")
    parser.add_argument("--minutes", type=float, help="the budget; leave out to only report")
    options = parser.parse_args()

    tests, starts, ends = [], [], []
    for path in glob.glob(os.path.join(options.results, "*.trx")):
        try:
            root = ET.parse(path).getroot()
            times = root.find(TRX + "Times")
            start, end = moment(times.get("start")), moment(times.get("finish"))
        except (ET.ParseError, AttributeError, ValueError) as error:
            # A test process that died while writing it; its own step has failed the job.
            print(f"::warning::{path} is not a whole TRX file, so its tests are left out: {error}")
            continue
        starts.append(start)
        ends.append(end)
        for result in root.iter(TRX + "UnitTestResult"):
            tests.append((seconds(result.get("duration", "0:0:0")), result.get("outcome"), result.get("testName")))

    if not tests:
        print(f"::error::No test result in {options.results}, so its time is unknown.")
        return 1

    tests.sort(key=lambda test: test[0], reverse=True)
    wall = (max(ends) - min(starts)).total_seconds() / 60
    print("The ten slowest tests:")
    for duration, outcome, name in tests[:10]:
        print(f"{duration:6.1f} s  {outcome:7}  {name}")
    print(f"{len(tests)} tests in {wall:.1f} min of wall time, {sum(test[0] for test in tests) / 60:.1f} min added up.")

    if options.minutes is None:
        return 0
    if wall > options.minutes * WARN:
        over = wall > options.minutes
        slowest = "; ".join(f"{duration:.0f} s {name}" for duration, _, name in tests[:5])
        print(
            f"::{'error' if over else 'warning'}::The tests took {wall:.1f} min of this job's budget of {options.minutes:g}. "
            f"What to do: docs/design/running-tests.md, \"The time budget\". The slowest: {slowest}")
        return 1 if over else 0
    print(f"Within the budget of {options.minutes:g} min.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
