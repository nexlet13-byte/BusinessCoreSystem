package jp.businesscore.attendance.request;

import java.security.Principal;
import java.time.Clock;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.format.DateTimeParseException;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.paidleave.PaidLeaveService;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 自分の申請の画面（一覧、打刻の修正・休暇・時間外・休日労働の申請、取消の申請、詳細、取下げ）。操作できるのは、ログイン中の本人の分だけ。 */
@Controller
@RequestMapping("/requests")
public class RequestController {

    /** 申請のサービス。 */
    private final RequestService service;

    /** 休暇のサービス。 */
    private final LeaveService leaves;

    /** 時間外・休日労働のサービス。 */
    private final OvertimeService overtimes;

    /** 取消のサービス。 */
    private final CancelService cancels;

    /** 年次有給休暇の付与・残日数（休暇の入力画面に残日数を出す）。 */
    private final PaidLeaveService paidLeave;

    /** 時計（入力の日時を日本時間として読む）。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service   申請のサービス
     * @param leaves    休暇のサービス
     * @param overtimes 時間外・休日労働のサービス
     * @param cancels   取消のサービス
     * @param paidLeave 年次有給休暇の付与・残日数
     * @param clock     時計
     */
    public RequestController(RequestService service, LeaveService leaves, OvertimeService overtimes,
                             CancelService cancels, PaidLeaveService paidLeave, Clock clock) {
        this.service = service;
        this.leaves = leaves;
        this.overtimes = overtimes;
        this.cancels = cancels;
        this.paidLeave = paidLeave;
        this.clock = clock;
    }

    /**
     * 自分の申請の一覧を出す。
     *
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String list(Principal principal, Model model) {
        model.addAttribute("requests", service.findMine(principal.getName()));
        return "requests/list";
    }

    /**
     * 打刻の修正の申請の入力画面を出す。
     *
     * @param sessionId 修正する記録の主キー（打刻漏れの追加なら指定しない）
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/new")
    public String newForm(@RequestParam(required = false) Long sessionId, Principal principal, Model model) {
        String in = "";
        String out = "";
        if (sessionId != null) {
            try {
                RequestService.Draft draft = service.draft(principal.getName(), sessionId);
                in = draft.clockIn();
                out = draft.clockOut();
            } catch (BusinessRuleException e) {
                model.addAttribute("error", e.getMessage());
                sessionId = null;
            }
        }
        fillForm(model, sessionId, in, out, "");
        return "requests/form";
    }

    /**
     * 打刻の修正を申請する。入力に誤りがあれば、入力を残して入力画面を出し直す。
     *
     * @param sessionId 修正する記録の主キー（追加なら指定しない）
     * @param clockIn   希望の出勤（{@code yyyy-MM-dd'T'HH:mm}）
     * @param clockOut  希望の退勤
     * @param reason    理由
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @param redirect  メッセージの受け渡し
     * @return 詳細へのリダイレクト、または入力画面
     */
    @PostMapping
    public String submit(@RequestParam(required = false) Long sessionId, @RequestParam String clockIn,
                         @RequestParam String clockOut, @RequestParam String reason, Principal principal,
                         Model model, RedirectAttributes redirect) {
        try {
            Long id = service.submitCorrection(principal.getName(), sessionId, parse(clockIn), parse(clockOut),
                    reason);
            redirect.addFlashAttribute("message", "申請しました。");
            return "redirect:/requests/" + id;
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            fillForm(model, sessionId, clockIn, clockOut, reason);
            return "requests/form";
        }
    }

    /**
     * 休暇の申請の入力画面を出す。
     *
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping({"/leave", "/leave/new"})
    public String newLeaveForm(Principal principal, Model model) {
        fillLeaveForm(model, principal.getName(), "", "FULL", "", "", "");
        return "requests/leave-form";
    }

    /**
     * 休暇を申請する。入力に誤りがあれば、入力を残して入力画面を出し直す。
     *
     * @param kind      種類（{@link LeaveKind} の名前）
     * @param unit      単位（{@link LeaveUnit} の名前）
     * @param start     開始日（{@code yyyy-MM-dd}）
     * @param end       終了日（半日は空でもよい）
     * @param reason    理由
     * @param compensates 代休が代わりにする休日労働の申請の主キー（代休だけ）
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @param redirect  メッセージの受け渡し
     * @return 詳細へのリダイレクト、または入力画面
     */
    @PostMapping("/leave")
    public String submitLeave(@RequestParam(defaultValue = "") String kind, @RequestParam(defaultValue = "") String unit,
                              @RequestParam(defaultValue = "") String start,
                              @RequestParam(defaultValue = "") String end, @RequestParam(defaultValue = "") String reason,
                              @RequestParam(required = false) Long compensates,
                              Principal principal, Model model, RedirectAttributes redirect) {
        try {
            LeaveKind leaveKind = parseEnum(LeaveKind.class, kind, "休暇の種類を選んでください。");
            // 代休のときだけ、休日労働のひもづけを使う（種類を切り替えたあとの選択の残りは無視する）
            Long link = leaveKind == LeaveKind.COMPENSATORY ? compensates : null;
            Long id = leaves.submit(principal.getName(), leaveKind,
                    parseEnum(LeaveUnit.class, unit, "単位（全日・午前休・午後休）を選んでください。"),
                    parseDate(start, "開始日を入力してください。"), end.isBlank() ? null : parseDate(end, "終了日の形式が正しくありません。"),
                    reason, link);
            redirect.addFlashAttribute("message", "申請しました。");
            return "redirect:/requests/" + id;
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            fillLeaveForm(model, principal.getName(), kind, unit.isBlank() ? "FULL" : unit, start, end, reason);
            model.addAttribute("compensates", compensates);
            return "requests/leave-form";
        }
    }

    /**
     * 時間外・休日労働の申請の入力画面を出す。
     *
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping({"/overtime", "/overtime/new"})
    public String newOvertimeForm(Model model) {
        fillOvertimeForm(model, "OVERTIME", "", "", "", "");
        return "requests/overtime-form";
    }

    /**
     * 時間外・休日労働を申請する。入力に誤りがあれば、入力を残して入力画面を出し直す。
     *
     * @param kind      種類（{@link OvertimeKind} の名前）
     * @param date      日付（{@code yyyy-MM-dd}）
     * @param start     開始の時刻（{@code HH:mm}）
     * @param end       終了の時刻（{@code HH:mm}）
     * @param reason    理由
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @param redirect  メッセージの受け渡し
     * @return 詳細へのリダイレクト、または入力画面
     */
    @PostMapping("/overtime")
    public String submitOvertime(@RequestParam(defaultValue = "") String kind,
                                 @RequestParam(defaultValue = "") String date,
                                 @RequestParam(defaultValue = "") String start,
                                 @RequestParam(defaultValue = "") String end,
                                 @RequestParam(defaultValue = "") String reason, Principal principal, Model model,
                                 RedirectAttributes redirect) {
        try {
            Long id = overtimes.submit(principal.getName(),
                    parseEnum(OvertimeKind.class, kind, "種類（時間外・休日労働）を選んでください。"),
                    parseDate(date, "日付を入力してください。"), parseTime(start, "開始の時刻を入力してください。"),
                    parseTime(end, "終了の時刻を入力してください。"), reason);
            redirect.addFlashAttribute("message", "申請しました。");
            return "redirect:/requests/" + id;
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            fillOvertimeForm(model, kind.isBlank() ? "OVERTIME" : kind, date, start, end, reason);
            return "requests/overtime-form";
        }
    }

    /**
     * 確定した申請（休暇・時間外・休日労働）の取消を申請する。
     *
     * @param id        取り消す申請の主キー
     * @param reason    理由
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 取消の申請の詳細（失敗したときは、元の申請の詳細）へのリダイレクト
     */
    @PostMapping("/{id}/cancel")
    public String cancel(@PathVariable Long id, @RequestParam(defaultValue = "") String reason, Principal principal,
                         RedirectAttributes redirect) {
        try {
            Long cancelId = cancels.submit(principal.getName(), id, reason);
            redirect.addFlashAttribute("message", "取消を申請しました。");
            return "redirect:/requests/" + cancelId;
        } catch (BusinessRuleException e) {
            redirect.addFlashAttribute("error", e.getMessage());
            return service.canView(id, principal.getName()) ? "redirect:/requests/" + id : "redirect:/requests";
        }
    }

    /**
     * 申請の詳細を出す。
     *
     * @param id        申請の主キー
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/{id}")
    public String detail(@PathVariable Long id, Principal principal, Model model) {
        model.addAttribute("view", service.get(id, principal.getName()));
        return "requests/detail";
    }

    /**
     * 申請を取り下げる。
     *
     * @param id        申請の主キー
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 詳細へのリダイレクト
     */
    @PostMapping("/{id}/withdraw")
    public String withdraw(@PathVariable Long id, Principal principal, RedirectAttributes redirect) {
        try {
            service.withdraw(id, principal.getName());
            redirect.addFlashAttribute("message", "取り下げました。");
        } catch (BusinessRuleException e) {
            redirect.addFlashAttribute("error", e.getMessage());
        } catch (NotFoundException e) {
            // 存在しない申請と、見てはいけない申請は、同じ応答にする（存在を知らせない）
            redirect.addFlashAttribute("error", "この申請は見つかりません。");
            return "redirect:/requests";
        }
        return "redirect:/requests/" + id;
    }

    /**
     * 入力画面に渡す値を入れる。
     *
     * @param model     画面に渡すデータ
     * @param sessionId 修正する記録の主キー
     * @param clockIn   出勤の入力
     * @param clockOut  退勤の入力
     * @param reason    理由の入力
     */
    private static void fillForm(Model model, Long sessionId, String clockIn, String clockOut, String reason) {
        model.addAttribute("sessionId", sessionId);
        model.addAttribute("clockIn", clockIn);
        model.addAttribute("clockOut", clockOut);
        model.addAttribute("reason", reason);
    }

    /**
     * 休暇の入力画面に渡す値を入れる。
     *
     * @param model      画面に渡すデータ
     * @param employeeNo 申請する社員の社員番号（年次有給休暇の残日数を出す）
     * @param kind       種類の入力
     * @param unit       単位の入力
     * @param start      開始日の入力
     * @param end        終了日の入力
     * @param reason     理由の入力
     */
    private void fillLeaveForm(Model model, String employeeNo, String kind, String unit, String start, String end,
                               String reason) {
        model.addAttribute("paid", paidLeave.statusOf(employeeNo));
        model.addAttribute("candidates", leaves.candidates(employeeNo));
        model.addAttribute("kinds", LeaveKind.values());
        model.addAttribute("units", LeaveUnit.values());
        model.addAttribute("kind", kind);
        model.addAttribute("unit", unit);
        model.addAttribute("start", start);
        model.addAttribute("end", end);
        model.addAttribute("reason", reason);
    }

    /**
     * 時間外・休日労働の入力画面に渡す値を入れる。
     *
     * @param model  画面に渡すデータ
     * @param kind   種類の入力
     * @param date   日付の入力
     * @param start  開始の入力
     * @param end    終了の入力
     * @param reason 理由の入力
     */
    private static void fillOvertimeForm(Model model, String kind, String date, String start, String end,
                                         String reason) {
        model.addAttribute("kinds", OvertimeKind.values());
        model.addAttribute("kind", kind);
        model.addAttribute("date", date);
        model.addAttribute("start", start);
        model.addAttribute("end", end);
        model.addAttribute("reason", reason);
    }

    /**
     * 入力の時刻を読む。
     *
     * @param text    {@code HH:mm}
     * @param message 読めないときのメッセージ
     * @return 時刻
     * @throws BusinessRuleException 読めないとき
     */
    private static LocalTime parseTime(String text, String message) {
        try {
            return LocalTime.parse(text.strip());
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException(message);
        }
    }

    /**
     * 入力の文字列を、列挙型にする。
     *
     * @param type    列挙型
     * @param text    入力
     * @param message 読めないときのメッセージ
     * @param <E>     列挙型
     * @return 列挙型の値
     * @throws BusinessRuleException 読めないとき
     */
    private static <E extends Enum<E>> E parseEnum(Class<E> type, String text, String message) {
        try {
            return Enum.valueOf(type, text.strip());
        } catch (IllegalArgumentException e) {
            throw new BusinessRuleException(message);
        }
    }

    /**
     * 入力の日付を読む。
     *
     * @param text    {@code yyyy-MM-dd}
     * @param message 読めないときのメッセージ
     * @return 日付
     * @throws BusinessRuleException 読めないとき
     */
    private static LocalDate parseDate(String text, String message) {
        try {
            return LocalDate.parse(text.strip());
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException(message);
        }
    }

    /**
     * 入力の日時（日本時間）を、時刻にする。
     *
     * @param text {@code yyyy-MM-dd'T'HH:mm}
     * @return 時刻
     * @throws BusinessRuleException 読めないとき
     */
    private Instant parse(String text) {
        try {
            return LocalDateTime.parse(text.strip()).atZone(clock.getZone()).toInstant();
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException("出勤と退勤の日時を入力してください。");
        }
    }
}
