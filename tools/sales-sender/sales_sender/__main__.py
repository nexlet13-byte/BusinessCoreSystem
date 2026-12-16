"""``python -m sales_sender`` で動かすための入口。"""

import sys

from sales_sender.cli import main

if __name__ == "__main__":
    sys.exit(main())
