package jp.businesscore.attendance.payroll;

import org.springframework.http.CacheControl;
import org.springframework.http.ContentDisposition;
import org.springframework.http.HttpHeaders;
import org.springframework.http.MediaType;
import org.springframework.http.ResponseEntity;

/** 給与明細の PDF の応答を作る（個人情報なので、キャッシュさせず、種類の推測もさせない）。 */
final class PayslipDownload {

    /** 構築できない（関数だけを持つ）。 */
    private PayslipDownload() {
    }

    /**
     * PDF のダウンロードの応答を作る。
     *
     * @param pdf      PDF の中身
     * @param fileName ファイル名（ASCII だけ。{@link #safe} を通したもの）
     * @return 応答
     */
    static ResponseEntity<byte[]> pdf(byte[] pdf, String fileName) {
        return ResponseEntity.ok()
                .contentType(MediaType.APPLICATION_PDF)
                .header(HttpHeaders.CONTENT_DISPOSITION, ContentDisposition.attachment().filename(fileName).build().toString())
                .cacheControl(CacheControl.noStore())
                .header("X-Content-Type-Options", "nosniff")
                .body(pdf);
    }

    /**
     * ファイル名に使える文字（英数字・「-」「_」）だけにする。
     *
     * @param text 元の文字列（社員番号など）
     * @return それ以外を「_」にした文字列
     */
    static String safe(String text) {
        return text.replaceAll("[^A-Za-z0-9_-]", "_");
    }
}
