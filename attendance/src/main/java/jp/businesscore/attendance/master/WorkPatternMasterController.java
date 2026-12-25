package jp.businesscore.attendance.master;

import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.DayOption;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternService;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.validation.BindingResult;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.ModelAttribute;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 勤務区分マスタの画面（管理者だけ）。 */
@Controller
@RequestMapping("/masters/work-patterns")
public class WorkPatternMasterController {

    /** 一覧に戻るリダイレクト先。 */
    private static final String LIST = "redirect:/masters/work-patterns";

    /** 勤務区分のサービス。 */
    private final WorkPatternService patterns;

    /**
     * コントローラーを作る。
     *
     * @param patterns 勤務区分のサービス
     */
    public WorkPatternMasterController(WorkPatternService patterns) {
        this.patterns = patterns;
    }

    /**
     * 勤務区分の一覧を表示する。
     *
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping
    public String list(Model model) {
        model.addAttribute("patterns", patterns.findAll());
        return "workpatterns/list";
    }

    /**
     * 登録画面を表示する。
     *
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping("/new")
    public String newForm(Model model) {
        model.addAttribute("form", new WorkPatternForm());
        return formView(model, null);
    }

    /**
     * 勤務区分を登録する。
     *
     * @param form   入力
     * @param result 入力の変換エラー
     * @param model  画面に渡す値
     * @param ra     リダイレクト先へ渡すメッセージ
     * @return 成功なら一覧へのリダイレクト、失敗なら入力画面
     */
    @PostMapping
    public String create(@ModelAttribute("form") WorkPatternForm form, BindingResult result, Model model,
                         RedirectAttributes ra) {
        if (!result.hasErrors()) {
            try {
                patterns.create(form.getName(), form.getStartTime(), form.getEndTime(), form.getBreakMinutes(),
                        form.getScheduledOffDays(), form.getLegalHolidayDay());
                ra.addFlashAttribute("message", "勤務区分を登録しました。");
                return LIST;
            } catch (BusinessRuleException e) {
                model.addAttribute("error", e.getMessage());
            }
        } else {
            model.addAttribute("error", "入力の形式が正しくありません（時刻は 09:00 の形、休憩は整数）。");
        }
        return formView(model, null);
    }

    /**
     * 編集画面を表示する。
     *
     * @param id    勤務区分の主キー
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping("/{id}/edit")
    public String editForm(@PathVariable Long id, Model model) {
        WorkPattern p = patterns.get(id);
        model.addAttribute("form", WorkPatternForm.from(p));
        return formView(model, p);
    }

    /**
     * 勤務区分を更新する。
     *
     * @param id     勤務区分の主キー
     * @param form   入力
     * @param result 入力の変換エラー
     * @param model  画面に渡す値
     * @param ra     リダイレクト先へ渡すメッセージ
     * @return 成功なら一覧へのリダイレクト、失敗なら入力画面
     */
    @PostMapping("/{id}")
    public String update(@PathVariable Long id, @ModelAttribute("form") WorkPatternForm form, BindingResult result,
                         Model model, RedirectAttributes ra) {
        if (!result.hasErrors()) {
            try {
                patterns.update(id, form.getVersion(), form.getName(), form.getStartTime(), form.getEndTime(),
                        form.getBreakMinutes(), form.getScheduledOffDays(), form.getLegalHolidayDay());
                ra.addFlashAttribute("message", "勤務区分を更新しました。");
                return LIST;
            } catch (BusinessRuleException e) {
                model.addAttribute("error", e.getMessage());
            }
        } else {
            model.addAttribute("error", "入力の形式が正しくありません（時刻は 09:00 の形、休憩は整数）。");
        }
        return formView(model, patterns.get(id));
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param id     勤務区分の主キー
     * @param active 有効にするなら true
     * @param ra     リダイレクト先へ渡すメッセージ
     * @return 一覧へのリダイレクト
     */
    @PostMapping("/{id}/active")
    public String setActive(@PathVariable Long id, @RequestParam boolean active, RedirectAttributes ra) {
        patterns.setActive(id, active);
        ra.addFlashAttribute("message", active ? "有効にしました。" : "無効にしました。");
        return LIST;
    }

    /**
     * 登録・編集の画面に、選択肢などを渡す。
     *
     * @param model 画面に渡す値
     * @param self  編集中の勤務区分（登録なら null）
     * @return テンプレート名
     */
    private String formView(Model model, WorkPattern self) {
        model.addAttribute("self", self);
        model.addAttribute("days", DayOption.all());
        return "workpatterns/form";
    }
}
