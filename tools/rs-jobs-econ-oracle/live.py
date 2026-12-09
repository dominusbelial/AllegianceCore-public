#!/usr/bin/env python3
"""Strict 1,200-tick H35-H46A extension; goldens only through check --write."""
import sys,check
if __name__=='__main__':
 sys.argv=[sys.argv[0],'--suite','live','--no-build'];check.main()
