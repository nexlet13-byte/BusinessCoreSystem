package jp.businesscore.attendance.payroll;

import java.awt.Color;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.text.Normalizer;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import org.apache.pdfbox.pdmodel.PDDocument;
import org.apache.pdfbox.pdmodel.PDPage;
import org.apache.pdfbox.pdmodel.PDPageContentStream;
import org.apache.pdfbox.pdmodel.common.PDRectangle;
import org.apache.pdfbox.pdmodel.font.PDFont;
import org.apache.pdfbox.pdmodel.font.PDType0Font;

/**
 * 給与明細を PDF にする（A4 縦、1人1ページ。全員分は1つの文書にまとめる）。
 * 日本語フォント（BIZ UDGothic、SIL Open Font License。{@code resources/fonts/README.md} を参照）はアプリに同梱し、実行する環境のフォントに頼らない。
 */
public final class PayslipPdfRenderer {

    /** 通常のフォントの場所（クラスパス）。 */
    private static final String REGULAR_FONT = "/fonts/BIZUDGothic-Regular.ttf";

    /** 太字のフォントの場所（クラスパス）。 */
    private static final String BOLD_FONT = "/fonts/BIZUDGothic-Bold.ttf";

    /** 左右の余白（pt）。 */
    private static final float MARGIN = 42f;

    /** 1行の高さ（pt）。 */
    private static final float ROW = 16f;

    /** 氏名を縮めても収まらないときに切る前の、最小の文字の大きさ（pt）。 */
    private static final float MIN_NAME_SIZE = 7f;

    /** 末尾の注記。 */
    private static final String[] NOTES = {
        "この明細は、ポートフォリオ用の簡易計算です。率と源泉所得税の表はサンプルで、",
        "実際の給与明細の代わりにはなりません。"};

    /** 構築できない（関数だけを持つ）。 */
    private PayslipPdfRenderer() {
    }

    /**
     * 明細を PDF にする。
     *
     * @param slips 明細（1件以上。1件ごとに1ページ）
     * @return PDF の中身
     * @throws IllegalArgumentException 明細が空のとき
     */
    public static byte[] render(List<PayslipView> slips) {
        if (slips.isEmpty()) {
            throw new IllegalArgumentException("明細がありません");
        }
        try (PDDocument doc = new PDDocument(); ByteArrayOutputStream out = new ByteArrayOutputStream()) {
            Fonts fonts = new Fonts(load(doc, REGULAR_FONT), load(doc, BOLD_FONT));
            for (PayslipView v : slips) {
                page(doc, fonts, v);
            }
            doc.save(out);
            return out.toByteArray();
        } catch (IOException e) {
            throw new UncheckedIOException(e);
        }
    }

    /**
     * 同梱のフォントを文書に埋め込む。
     *
     * @param doc  文書
     * @param path クラスパス上の場所
     * @return フォント
     * @throws IOException 読めないとき
     */
    private static PDFont load(PDDocument doc, String path) throws IOException {
        try (InputStream in = PayslipPdfRenderer.class.getResourceAsStream(path)) {
            if (in == null) {
                throw new IOException("フォントがありません: " + path);
            }
            return PDType0Font.load(doc, in, true);
        }
    }

    /**
     * 1人分のページを描く。
     *
     * @param doc   文書
     * @param fonts フォント
     * @param v     明細
     * @throws IOException 書けないとき
     */
    private static void page(PDDocument doc, Fonts fonts, PayslipView v) throws IOException {
        PDPage page = new PDPage(PDRectangle.A4);
        doc.addPage(page);
        float right = page.getMediaBox().getWidth() - MARGIN;
        float y = page.getMediaBox().getHeight() - 60f;
        try (PDPageContentStream cs = new PDPageContentStream(doc, page)) {
            Pen pen = new Pen(cs, fonts);
            pen.text(fonts.bold, 18, MARGIN, y, "給与明細書");
            pen.textRight(fonts.bold, 13, right, y, v.monthLabel());
            y -= 26;
            pen.fitted(fonts.regular, 11, MARGIN, y, right - MARGIN - 160, v.employeeNo() + "　" + v.employeeName());
            pen.textRight(fonts.regular, 10, right, y, "支給日　" + v.paymentDate());
            y -= 10;
            pen.rule(MARGIN, right, y);
            y -= 22;

            y = section(pen, fonts, "勤怠", v.attendance(), MARGIN, right, y);
            y = section(pen, fonts, "支給", v.earnings(), MARGIN, right, y);
            y = total(pen, fonts, "総支給額", v.gross(), MARGIN, right, y);
            y = section(pen, fonts, "控除", v.deductions(), MARGIN, right, y);
            y = total(pen, fonts, "控除合計", v.totalDeductions(), MARGIN, right, y);
            y -= 6;
            pen.fill(new Color(0xE8F0FE), MARGIN, y - 6, right - MARGIN, ROW + 8);
            pen.text(fonts.bold, 13, MARGIN + 6, y, "差引支給額（振込額）");
            pen.textRight(fonts.bold, 13, right - 6, y, v.net() + " 円");
            y -= 26;
            pen.textRight(fonts.regular, 9, right, y, "参考：源泉所得税の課税対象額　" + v.taxable() + " 円");

            float noteY = 56;
            for (String line : NOTES) {
                pen.text(fonts.regular, 8, MARGIN, noteY, line);
                noteY -= 11;
            }
        }
    }

    /**
     * 見出しと、項目の並びを描く。
     *
     * @param pen   筆
     * @param fonts フォント
     * @param title 見出し
     * @param lines 項目
     * @param left  左端
     * @param right 右端
     * @param top   描き始めの縦の位置
     * @return 次に描く縦の位置
     * @throws IOException 書けないとき
     */
    private static float section(Pen pen, Fonts fonts, String title, List<PayslipView.Line> lines, float left,
                                 float right, float top) throws IOException {
        float y = top;
        pen.fill(new Color(0xEEEEEE), left, y - 4, right - left, ROW);
        pen.text(fonts.bold, 10, left + 6, y, title);
        y -= ROW + 4;
        for (PayslipView.Line l : lines) {
            pen.text(fonts.regular, 10, left + 6, y, l.label());
            pen.textRight(fonts.regular, 10, right - 6, y, l.value());
            y -= ROW;
        }
        return y - 6;
    }

    /**
     * 小計の行（太字）を描く。
     *
     * @param pen   筆
     * @param fonts フォント
     * @param label 項目名
     * @param value 値
     * @param left  左端
     * @param right 右端
     * @param top   描く縦の位置
     * @return 次に描く縦の位置
     * @throws IOException 書けないとき
     */
    private static float total(Pen pen, Fonts fonts, String label, String value, float left, float right,
                               float top) throws IOException {
        pen.rule(left, right, top + 12);
        pen.text(fonts.bold, 11, left + 6, top, label);
        pen.textRight(fonts.bold, 11, right - 6, top, value);
        return top - ROW - 12;
    }

    /**
     * 2つのフォント。
     *
     * @param regular 通常
     * @param bold    太字
     */
    private record Fonts(PDFont regular, PDFont bold) {
    }

    /** 描く道具（フォントにない文字は「?」にして描く）。 */
    private static final class Pen {

        /** ページの描画先。 */
        private final PDPageContentStream cs;

        /** フォントごとの、文字が描けるかの控え。 */
        private final Map<PDFont, Map<Integer, Boolean>> supported = new HashMap<>();

        /**
         * 筆を作る。
         *
         * @param cs    ページの描画先
         * @param fonts フォント（描ける文字の控えを用意する）
         */
        Pen(PDPageContentStream cs, Fonts fonts) {
            this.cs = cs;
            supported.put(fonts.regular, new HashMap<>());
            supported.put(fonts.bold, new HashMap<>());
        }

        /**
         * 文字を左寄せで描く。
         *
         * @param font フォント
         * @param size 文字の大きさ（pt）
         * @param x    左端
         * @param y    基準線の縦の位置
         * @param text 文字
         * @throws IOException 書けないとき
         */
        void text(PDFont font, float size, float x, float y, String text) throws IOException {
            String t = clean(font, text);
            cs.beginText();
            cs.setFont(font, size);
            cs.newLineAtOffset(x, y);
            cs.showText(t);
            cs.endText();
        }

        /**
         * 文字を右寄せで描く。
         *
         * @param font  フォント
         * @param size  文字の大きさ（pt）
         * @param right 右端
         * @param y     基準線の縦の位置
         * @param text  文字
         * @throws IOException 書けないとき
         */
        void textRight(PDFont font, float size, float right, float y, String text) throws IOException {
            String t = clean(font, text);
            text(font, size, right - width(font, size, t), y, t);
        }

        /**
         * 幅に収まるように、文字を縮めて（それでも収まらなければ切って）左寄せで描く。
         *
         * @param font     フォント
         * @param size     文字の大きさの上限（pt）
         * @param x        左端
         * @param y        基準線の縦の位置
         * @param maxWidth 使える幅
         * @param text     文字
         * @throws IOException 書けないとき
         */
        void fitted(PDFont font, float size, float x, float y, float maxWidth, String text) throws IOException {
            String t = clean(font, text);
            float s = size;
            while (s > MIN_NAME_SIZE && width(font, s, t) > maxWidth) {
                s -= 0.5f;
            }
            while (t.codePointCount(0, t.length()) > 1 && width(font, s, t) > maxWidth) {
                // 補助文字（サロゲートペア）を割らないように、1文字（コードポイント）ずつ削る
                t = t.substring(0, t.offsetByCodePoints(t.length(), -1));
            }
            text(font, s, x, y, t);
        }

        /**
         * 横線を引く。
         *
         * @param x1 左端
         * @param x2 右端
         * @param y  縦の位置
         * @throws IOException 書けないとき
         */
        void rule(float x1, float x2, float y) throws IOException {
            cs.setStrokingColor(Color.GRAY);
            cs.setLineWidth(0.5f);
            cs.moveTo(x1, y);
            cs.lineTo(x2, y);
            cs.stroke();
        }

        /**
         * 長方形を塗る。
         *
         * @param color 色
         * @param x     左下の横
         * @param y     左下の縦
         * @param w     幅
         * @param h     高さ
         * @throws IOException 書けないとき
         */
        void fill(Color color, float x, float y, float w, float h) throws IOException {
            cs.setNonStrokingColor(color);
            cs.addRect(x, y, w, h);
            cs.fill();
            cs.setNonStrokingColor(Color.BLACK);
        }

        /**
         * 文字列の幅（pt）。
         *
         * @param font フォント
         * @param size 文字の大きさ（pt）
         * @param text 文字（{@link #clean} を通したもの）
         * @return 幅
         * @throws IOException 幅を調べられないとき
         */
        float width(PDFont font, float size, String text) throws IOException {
            return font.getStringWidth(text) / 1000f * size;
        }

        /**
         * 描ける文字列にする。NFC に正規化し（分解された濁点を合成する）、異体字セレクタは取り除き（基本の字で描く）、
         * フォントにない文字・制御文字は「?」に置き換える（描けない文字で文書全体が失敗しないように）。
         *
         * @param font フォント
         * @param text 元の文字列
         * @return 描ける文字列
         */
        String clean(PDFont font, String text) {
            StringBuilder sb = new StringBuilder();
            Map<Integer, Boolean> cache = supported.get(font);
            Normalizer.normalize(text, Normalizer.Form.NFC).codePoints()
                    .filter(cp -> !isVariationSelector(cp))
                    .forEach(cp -> {
                        boolean ok = cache.computeIfAbsent(cp, c -> canDraw(font, c));
                        sb.appendCodePoint(ok ? cp : '?');
                    });
            return sb.toString();
        }

        /**
         * 異体字セレクタか。
         *
         * @param codePoint 文字
         * @return 異体字セレクタのとき true
         */
        private static boolean isVariationSelector(int codePoint) {
            return codePoint >= 0xFE00 && codePoint <= 0xFE0F || codePoint >= 0xE0100 && codePoint <= 0xE01EF;
        }

        /**
         * 1文字が描けるか。
         *
         * @param font      フォント
         * @param codePoint 文字
         * @return 描けるとき true
         */
        private static boolean canDraw(PDFont font, int codePoint) {
            if (Character.isISOControl(codePoint)) {
                return false;
            }
            try {
                font.encode(new String(Character.toChars(codePoint)));
                return true;
            } catch (IOException | IllegalArgumentException e) {
                return false;
            }
        }
    }
}
