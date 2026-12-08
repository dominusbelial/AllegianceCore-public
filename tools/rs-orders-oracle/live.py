#!/usr/bin/env python3
"""Strict live-sourced H35-H45 chain; use check.py --write to refresh goldens."""
import sys
import check
if __name__=='__main__':
 sys.argv=[sys.argv[0],'--suite','live','--no-build']
 check.main()
