# 同梱のフォント

給与明細の PDF（`PayslipPdfRenderer`）で使う日本語フォント。Linux の CI やコンテナにも日本語フォントがないため、アプリに同梱する。

- **BIZ UDGothic**（Regular・Bold）。Morisawa が作り、Google Fonts が公開している。ライセンスは SIL Open Font License 1.1（`OFL.txt`）。入手元：https://github.com/googlefonts/morisawa-biz-ud-gothic （`fonts/ttf/`）。
- PDFBox は CFF（OTF）の日本語フォントを埋め込めないため、TrueType の BIZ UDGothic を選んだ（基幹側 .NET の Noto Sans JP は OTF のため使えない）。
- 元は1つが約4.6MB。**使う文字を JIS X 0208・JIS X 0213:2004（第3・第4水準）・Windows の拡張（NEC・IBM。髙・﨑など）と、ASCII・半角カナに絞って**、約3.5MB にしている（PDF には、使った文字の分だけが埋め込まれる）。範囲外の文字は、PDF では「?」で描く。**元の BIZ UDGothic に字がない 𠮷（U+20BB7、つちよし）は描けない**（「?」になる）。異体字セレクタは取り除き（基本の字で描く）、描く前に NFC に正規化する（分解された濁点を合成する）。
- 予約フォント名（Reserved Font Name）の指定はないので、絞った版も元の名前のまま同梱している。

絞り込みに使ったスクリプト（`pip install fonttools` のうえ、元の TTF と同じ場所で実行。出力は `*-subset.ttf`）：

```python
import sys
from fontTools import subset
from fontTools.ttLib import TTFont

def jis_ranges():
    """JIS X 0208 と JIS X 0213:2004（第3・第4水準）と、Windows の拡張（NEC・IBM。﨑など）の文字。"""
    cps = set()
    for hi in range(0xA1, 0xFF):
        for lo in range(0xA1, 0xFF):
            for codec, raw in (("euc_jis_2004", bytes([hi, lo])), ("euc_jis_2004", bytes([0x8F, hi, lo]))):
                try:
                    cps.add(ord(raw.decode(codec)))
                except (UnicodeDecodeError, TypeError):
                    pass
    for hi in list(range(0x81, 0xA0)) + list(range(0xE0, 0xFD)):
        for lo in range(0x40, 0xFD):
            try:
                cps.add(ord(bytes([hi, lo]).decode("cp932")))
            except (UnicodeDecodeError, TypeError):
                pass
    return {c for c in cps if not (0xE000 <= c <= 0xF8FF)}


cps = jis_ranges()
cps |= set(range(0x20, 0x7F))            # ASCII
cps |= set(range(0xFF61, 0xFF9F + 1))    # 半角カナ
cps |= {0x3000, 0xA5, 0x203E, 0x2212, 0xFF5E, 0x2015}  # 全角空白・円・マイナス等
print(len(cps), "code points")
for name in ("Regular", "Bold"):
    opts = subset.Options()
    opts.layout_features = ["*"]
    opts.name_IDs = ["*"]
    opts.notdef_outline = True
    opts.glyph_names = False
    opts.hinting = False
    opts.drop_tables += ["DSIG"]
    f = TTFont(f"BIZUDGothic-{name}.ttf")
    s = subset.Subsetter(opts)
    s.populate(unicodes=sorted(cps))
    s.subset(f)
    f.save(f"BIZUDGothic-{name}-subset.ttf")
```
