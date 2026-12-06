#!/usr/bin/env python3
"""Run the RS-H18/H19 public/private equality tests (real missing-corpus skips)."""
from pathlib import Path
import runpy
runpy.run_path(str(Path(__file__).resolve().parents[2] / 'tests/Allegiance.Server.Rust.Tests/test_igc_oracle.py'), run_name='__main__')
