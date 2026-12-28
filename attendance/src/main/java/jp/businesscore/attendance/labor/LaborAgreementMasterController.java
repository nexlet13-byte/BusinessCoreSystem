package jp.businesscore.attendance.labor;

import java.security.Principal;
import java.time.Clock;
import java.time.LocalTime;
import java.time.format.DateTimeParseException;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 36協定の設定の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。 */
@Controller
@RequestMapping("/masters/labor-agreement")
public class LaborAgreementMasterController {

    /** 画面に戻るリダイレクト先。 */
    private static final String INDEX = "redirect:/masters/labor-agreement";

    /** 設定のサービス。 */
    private final LaborAgreementService service;

    /** 時計（表示のタイムゾーンに使う）。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service 設定のサービス
     * @param clock   時計
     */
    public LaborAgreementMasterController(LaborAgreementService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 設定の画面を出す。
     *
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(Model model) {
        model.addAttribute("settings", service.current());
        model.addAttribute("zone", clock.getZone());
        return "labor/index";
    }

    /**
     * 設定を保存する。
     *
     * @param specialClause  特別条項があるか（チェックなしなら送られない）
     * @param yearStartMonth 年の起算月
     * @param dayBoundary    日付の境界（{@code HH:mm}）
     * @param deadlineMonths 代休を取れる期限（か月。0 は期限なし。送られなければ、いまの値のまま）
     * @param version        画面を開いたときの版
     * @param principal      変更する管理者
     * @param ra             メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping
    public String save(@RequestParam(name = "specialClause", defaultValue = "false") boolean specialClause,
                       @RequestParam int yearStartMonth, @RequestParam String dayBoundary,
                       @RequestParam(required = false) String deadlineMonths,
                       @RequestParam long version, Principal principal,
                       RedirectAttributes ra) {
        try {
            if (deadlineMonths == null) {
                service.update(specialClause, yearStartMonth, parseTime(dayBoundary), version, principal.getName());
            } else {
                service.update(specialClause, yearStartMonth, parseTime(dayBoundary), parseMonths(deadlineMonths),
                        version, principal.getName());
            }
            ra.addFlashAttribute("message", "設定を保存しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return INDEX;
    }

    /**
     * 代休の期限（か月）を読む。
     *
     * @param text 入力
     * @return 月数
     * @throws BusinessRuleException 空か、整数でないとき
     */
    private static int parseMonths(String text) {
        try {
            return Integer.parseInt(text.strip());
        } catch (NumberFormatException e) {
            throw new BusinessRuleException("代休の期限は、0〜12の整数で指定してください（0は期限なし）。");
        }
    }

    /**
     * 時刻（HH:mm）を読む。
     *
     * @param text 入力
     * @return 時刻
     * @throws BusinessRuleException 形式が正しくないとき
     */
    private static LocalTime parseTime(String text) {
        try {
            return LocalTime.parse(text.strip());
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException("日付の境界の形式が正しくありません（例 05:00）。");
        }
    }
}
