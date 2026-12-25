package jp.businesscore.attendance.route;

import java.util.List;
import jp.businesscore.attendance.request.RouteStep;

/**
 * 申請者に適用される承認ルートと、その出どころ。
 *
 * @param source どの設定から決まったか
 * @param steps  段の並び（1段以上）
 */
public record ResolvedRoute(Source source, List<RouteStep> steps) {

    /** ルートの出どころ。優先順に、社員ごとの例外・部署・既定。 */
    public enum Source {
        /** 社員ごとの例外。 */
        EMPLOYEE("社員ごとの例外"),
        /** 部署のルート。 */
        DEPARTMENT("部署のルート"),
        /** 既定（設定なし）。 */
        DEFAULT("既定（設定なし）");

        /** 表示名。 */
        private final String label;

        Source(String label) {
            this.label = label;
        }

        /**
         * 表示名を返す。
         *
         * @return 表示名
         */
        public String getLabel() {
            return label;
        }
    }
}
