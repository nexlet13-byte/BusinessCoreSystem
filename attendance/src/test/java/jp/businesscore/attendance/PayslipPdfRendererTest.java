package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.io.IOException;
import java.time.YearMonth;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.payroll.PayslipPdfRenderer;
import jp.businesscore.attendance.payroll.PayslipView;
import jp.businesscore.attendance.payroll.PayslipView.Line;
import org.apache.pdfbox.Loader;
import org.apache.pdfbox.pdmodel.PDDocument;
import org.apache.pdfbox.text.PDFTextStripper;
import org.junit.jupiter.api.Test;

/** 給与明細の PDF の描画（データベースなしの単体の試験）。 */
class PayslipPdfRendererTest {

    /**
     * 試験用の明細を作る。
     *
     * @param no   社員番号
     * @param name 氏名
     * @return 明細
     */
    private static PayslipView view(String no, String name) {
        List<Line> work = List.of(new Line("所定労働日数", "20 日"), new Line("深夜", "1:30"));
        List<Line> pay = new ArrayList<>(List.of(new Line("基本給", "300,000"), new Line("欠勤控除", "-15,000")));
        List<Line> ded = List.of(new Line("健康保険", "15,000"), new Line("源泉所得税", "4,170"));
        return new PayslipView(YearMonth.of(2076, 12), "2077年1月25日", no, name, work, pay, "285,000", ded,
                "19,170", "265,830", "260,000");
    }

    /**
     * PDF から文字を取り出す。
     *
     * @param pdf PDF の中身
     * @return 全ページの文字
     * @throws IOException 読めないとき
     */
    private static String text(byte[] pdf) throws IOException {
        try (PDDocument doc = Loader.loadPDF(pdf)) {
            return new PDFTextStripper().getText(doc);
        }
    }

    /**
     * PDF のページ数。
     *
     * @param pdf PDF の中身
     * @return ページ数
     * @throws IOException 読めないとき
     */
    private static int pages(byte[] pdf) throws IOException {
        try (PDDocument doc = Loader.loadPDF(pdf)) {
            return doc.getNumberOfPages();
        }
    }

    @Test
    void rendersJapaneseTextAndNumbers() throws IOException {
        byte[] pdf = PayslipPdfRenderer.render(List.of(view("E0001", "山田　太郎")));

        assertThat(new String(pdf, 0, 5, java.nio.charset.StandardCharsets.US_ASCII)).isEqualTo("%PDF-");
        String t = text(pdf);
        assertThat(t).contains("給与明細書", "2076年12月分", "E0001", "山田　太郎", "2077年1月25日", "基本給", "300,000",
                "欠勤控除", "-15,000", "総支給額", "285,000", "控除合計", "19,170", "差引支給額", "265,830", "260,000");
    }

    @Test
    void drawsCommonVariantKanjiInNames() throws IOException {
        String t = text(PayslipPdfRenderer.render(List.of(view("E1", "髙橋　﨑山"))));

        assertThat(t).contains("髙橋").contains("﨑山").doesNotContain("?橋");
    }

    @Test
    void doesNotMentionEmployerCosts() throws IOException {
        String t = text(PayslipPdfRenderer.render(List.of(view("E0001", "山田"))));

        assertThat(t).doesNotContain("会社負担").doesNotContain("労災");
    }

    @Test
    void oneEmployeePerPage() throws IOException {
        byte[] pdf = PayslipPdfRenderer.render(List.of(view("E1", "一"), view("E2", "二"), view("E3", "三")));

        assertThat(pages(pdf)).isEqualTo(3);
        assertThat(text(pdf)).contains("E1", "E2", "E3");
    }

    @Test
    void longNamesAndUnsupportedCharactersDoNotFail() throws IOException {
        String longName = "あ".repeat(200);
        byte[] pdf = PayslipPdfRenderer.render(List.of(view("E1", longName), view("E2", "絵文字😀と\u0007制御")));

        assertThat(pages(pdf)).isEqualTo(2);
        assertThat(text(pdf)).contains("E2").contains("と").contains("制御");
    }

    @Test
    void emptyListIsRefused() {
        assertThatThrownBy(() -> PayslipPdfRenderer.render(List.of())).isInstanceOf(IllegalArgumentException.class);
    }

    @Test
    void fontIsSubsetSoTheFileStaysSmall() {
        byte[] pdf = PayslipPdfRenderer.render(List.of(view("E1", "山田")));
        byte[] many = PayslipPdfRenderer.render(
                java.util.stream.IntStream.range(0, 50).mapToObj(i -> view("E" + i, "山田")).toList());

        System.out.println("PDF size 1 page = " + pdf.length + ", 50 pages = " + many.length);
        assertThat(pdf.length).isLessThan(1_000_000);
        assertThat(many.length).isLessThan(pdf.length + 50 * 20_000);
    }
}
