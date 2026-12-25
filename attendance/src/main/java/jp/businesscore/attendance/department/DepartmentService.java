package jp.businesscore.attendance.department;

import java.util.List;
import java.util.regex.Pattern;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 部署のマスタの登録・更新。 */
@Service
@Transactional
public class DepartmentService {

    /** 部署コードの形（英数字とハイフン、20文字以内）。 */
    private static final Pattern CODE = Pattern.compile("[A-Za-z0-9-]{1,20}");

    /** 部署名の最大の長さ。 */
    public static final int MAX_NAME_LENGTH = 50;

    /** 主キーを指定しない（除外なし）ことを表す値。 */
    private static final long NO_EXCLUDE = -1L;

    /** 部署のリポジトリ。 */
    private final DepartmentRepository departments;

    /**
     * サービスを作る。
     *
     * @param departments 部署のリポジトリ
     */
    public DepartmentService(DepartmentRepository departments) {
        this.departments = departments;
    }

    /**
     * 全部署を、コードの順で返す（無効な部署も含む）。
     *
     * @return 部署の一覧
     */
    @Transactional(readOnly = true)
    public List<Department> findAll() {
        return departments.findAllByOrderByCode();
    }

    /**
     * 部署を1件取得する。
     *
     * @param id 主キー
     * @return 部署
     * @throws NotFoundException 見つからないとき
     */
    @Transactional(readOnly = true)
    public Department get(Long id) {
        return departments.findById(id).orElseThrow(() -> new NotFoundException("部署 " + id));
    }

    /**
     * 部署を登録する。
     *
     * @param code 部署コード（英数字とハイフン、20文字以内）
     * @param name 部署名
     * @return 登録した部署
     * @throws BusinessRuleException 規則に反するとき
     */
    public Department create(String code, String name) {
        String c = code == null ? "" : code.strip();
        if (!CODE.matcher(c).matches()) {
            throw new BusinessRuleException("部署コードは、英数字とハイフンで20文字以内にしてください。");
        }
        if (departments.existsByCodeAndIdNot(c, NO_EXCLUDE)) {
            throw new BusinessRuleException("この部署コードは登録済みです。");
        }
        return departments.save(new Department(c, validateName(name, NO_EXCLUDE)));
    }

    /**
     * 部署名を更新する。
     *
     * @param id              主キー
     * @param expectedVersion 画面を開いたときの版
     * @param name            新しい部署名
     * @return 更新した部署
     * @throws BusinessRuleException 規則に反するとき、他の人が先に更新したとき
     */
    public Department rename(Long id, long expectedVersion, String name) {
        Department d = get(id);
        if (d.getVersion() != expectedVersion) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        d.rename(validateName(name, id));
        return departments.saveAndFlush(d);
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param id     主キー
     * @param active 有効にするなら true
     */
    public void setActive(Long id, boolean active) {
        get(id).setActive(active);
    }

    /**
     * 部署名を検査して、前後の空白を除いた名前を返す。
     *
     * @param name      入力
     * @param excludeId 重複の検査から除く部署
     * @return 整えた名前
     */
    private String validateName(String name, long excludeId) {
        String n = name == null ? "" : name.strip();
        if (n.isEmpty() || n.length() > MAX_NAME_LENGTH) {
            throw new BusinessRuleException("部署名は1〜" + MAX_NAME_LENGTH + "文字で入力してください。");
        }
        if (departments.existsByNameAndIdNot(n, excludeId)) {
            throw new BusinessRuleException("同じ名前の部署があります。");
        }
        return n;
    }
}
