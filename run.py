"""Entry point for the packaged exe (and `python run.py`)."""
import sys

from tracker.__main__ import main

if __name__ == "__main__":
    main(sys.argv[1:])
