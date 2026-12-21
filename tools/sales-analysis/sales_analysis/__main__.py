"""python -m sales_analysis で起動するための入口。"""

import sys

from sales_analysis.cli import main

if __name__ == "__main__":
    sys.exit(main())
