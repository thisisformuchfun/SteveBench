"""Replay one saved design through the published checks."""
import argparse
import json
from pathlib import Path

import judge


def main():
    cases = json.loads((Path(__file__).with_name("suite.json")).read_text(encoding="utf-8"))["cases"]
    by_id = {case["id"]: case for case in cases}
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=by_id)
    parser.add_argument("submission", type=Path, help="Directory containing the model's saved artifact")
    args = parser.parse_args()
    if not args.submission.is_dir():
        parser.error("Choose an existing submission directory.")
    checks = judge.grade(by_id[args.case], args.submission.resolve())
    for name, passed in checks.items():
        print(f"{'PASS' if passed else 'FAIL'}  {name}")
    return 0 if all(checks.values()) else 1


if __name__ == "__main__":
    raise SystemExit(main())
