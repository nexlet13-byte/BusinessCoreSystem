# 全体の図

システム全体を図でつかむための資料です。細かい処理は、各機能の詳細設計を参照してください。

読む順番：**この資料（全体）** → 詳細設計（機能の概要）→ 処理詳細（手順と分岐）

| 図 | 分かること |
|---|---|
| [1. ユースケース図](#1-ユースケース図) | 誰が何をするか |
| [2. クラス図](#2-クラス図) | データと処理が、どのクラスにあるか |
| [3. CRUD 図](#3-crud-図) | どの操作が、どのテーブルを変えるか |

## 1. ユースケース図

初期データの権限で、各部署が登録・変更できる操作です。照会は、どの部署もほとんどの機能でできます。実際の権限は、部署と社員ごとに画面で変えられます。

### 販売業務

```mermaid
flowchart LR
    sales["👤 営業部"]
    acc["👤 経理部"]

    subgraph system["基幹業務システム"]
        u1(["受注を登録する"])
        u2(["出荷する"])
        u3(["直接売上を登録する"])
        u4(["売上を訂正・取り消す"])
        u5(["納品書を発行する"])
        u6(["請求を締める"])
        u7(["請求書を発行する"])
        u8(["入金を登録する"])
        u9(["元帳・試算表を見る"])
    end

    sales --- u1
    sales --- u2
    sales --- u3
    sales --- u4
    sales --- u5
    acc --- u6
    acc --- u7
    acc --- u8
    acc --- u9
```

### マスタと設定

```mermaid
flowchart LR
    sales["👤 営業部"]
    acc["👤 経理部"]
    admin["👤 管理部・管理者"]

    subgraph system["基幹業務システム"]
        m1(["得意先・納入先を管理する"])
        m2(["商品・単位・区分を管理する"])
        m3(["会社情報を管理する"])
        m4(["休日を管理する"])
        m5(["部署・社員を管理する"])
        m6(["権限を設定する"])
    end

    sales --- m1
    sales --- m2
    acc --- m3
    acc --- m4
    admin --- m5
    admin --- m6
```

管理部・管理者は、販売業務を含むすべての操作ができます。

## 2. クラス図

ドメイン層（`src/BusinessCore.Domain`）の主なクラスです。属性とメソッドは代表的なものだけを載せています。

線の意味：◆は「中に持つ（一緒に保存・削除する）」、矢印は「参照する」。

### 販売・請求・会計

```mermaid
classDiagram
    direction LR

    class SalesOrder["SalesOrder（受注）"] {
        OrderDate
        Status
        SetContents()
        Cancel()
        RecordShipment()
        MarkLost()
    }
    class SalesOrderLine["SalesOrderLine（受注明細）"]
    class SalesSlip["SalesSlip（出荷・売上伝票）"] {
        ShipmentDate
        SalesDate
        BillingDate
        Status
        Ship()$
        Direct()$
        Post()
        Reverse()
        Correct()
        CancelShipment()
    }
    class SalesSlipLine["SalesSlipLine（売上明細）"]
    class SalesSlipTax["SalesSlipTax（伝票の消費税）"]
    class Invoice["Invoice（請求書）"] {
        ClosingDate
        DueDate
        PreviousAmount
        BilledAmount
        Status
        Close()$
        Cancel()
    }
    class InvoiceTax["InvoiceTax（請求の消費税）"]
    class Receipt["Receipt（入金）"] {
        ReceiptDate
        Total
        Register()$
        Reverse()
    }
    class ReceiptLine["ReceiptLine（入金明細）"]
    class JournalEntry["JournalEntry（仕訳）"] {
        EntryDate
        Create()$
        Reverse()
    }
    class JournalLine["JournalLine（仕訳明細）"]
    class Account["Account（勘定科目）"]

    SalesOrder "1" *-- "1..*" SalesOrderLine
    SalesSlip "*" --> "0..1" SalesOrder : 出荷元
    SalesSlip "1" *-- "1..*" SalesSlipLine
    SalesSlip "1" *-- "*" SalesSlipTax
    SalesSlip "*" --> "0..1" Invoice : 請求先の請求書
    Receipt "*" --> "0..1" Invoice : 載せた請求書
    Receipt "1" *-- "1..*" ReceiptLine
    Invoice "1" *-- "*" InvoiceTax
    SalesSlip "1" --> "0..1" JournalEntry : 売上
    Receipt "1" --> "1" JournalEntry : 入金
    Invoice "1" --> "0..2" JournalEntry : 税の調整と取消
    JournalEntry "1" *-- "2..*" JournalLine
    JournalLine "*" --> "1" Account
```

受注は簿記上の取引ではないので、仕訳を持ちません。直接売上の伝票は、出荷元の受注がありません。

### マスタ

```mermaid
classDiagram
    direction LR

    class Customer["Customer（得意先）"] {
        ClosingType
        ClosingDayValues
        PaymentTerm
        RevenueRecognitionBasis
        PaymentDueDateFor()
    }
    class DeliveryDestination["DeliveryDestination（納入先）"]
    class Product["Product（商品）"]
    class ProductUnit["ProductUnit（販売単位）"] {
        PriceFor()
    }
    class UnitOfMeasure["UnitOfMeasure（単位）"]
    class Department["Department（部署）"]
    class Employee["Employee（社員）"]
    class DepartmentAccessRule["DepartmentAccessRule（部署の権限）"]
    class EmployeeAccessRule["EmployeeAccessRule（社員の権限）"]
    class CompanyProfile["CompanyProfile（会社）"]
    class SealImage["SealImage（印影）"]

    Customer "*" --> "0..1" Customer : 請求先
    DeliveryDestination "*" --> "1" Customer
    Product "1" *-- "*" ProductUnit
    ProductUnit "*" --> "1" UnitOfMeasure
    Employee "*" --> "0..1" Department : 所属
    DepartmentAccessRule "*" --> "1" Department
    EmployeeAccessRule "*" --> "1" Employee
    CompanyProfile "1" --> "0..1" SealImage : 社印
    Employee "1" --> "0..1" SealImage : 担当者印
```

### 層の呼び出し（請求締めの例）

```mermaid
flowchart LR
    view["画面<br>Closing.cshtml"] --> ctl["Web<br>InvoicesController"]
    ctl --> svc["Application<br>ClosingService"]
    svc --> dom["Domain<br>Invoice / ClosingSummary"]
    svc --> db[("Infrastructure<br>EF Core → SQL Server")]
```

どの機能も、この順で呼び出します。業務の判断と計算は Domain、データの取得と保存の流れは Application にあります。

## 3. CRUD 図

C：追加、R：参照、U：更新、D：削除（行を消す）。明細と税の内訳のテーブルは、親の伝票に含めます。

### 販売業務

| 操作 | 受注 | 売上伝票 | 請求書 | 入金 | 仕訳 | 送信の記録 | 得意先 | 商品・単位 | 会社 |
|---|---|---|---|---|---|---|---|---|---|
| 受注の登録 | C | | | | | CR | R | R | R |
| 受注の変更 | RU | | | | | | R | R | R |
| 受注の取消・失注 | RU | | | | | | | | |
| 出荷 | RU | C | | | C ※1 | CR | R | R | |
| 直接売上 | | CR | | | C | CR | R | R | R |
| 検収（売上計上） | | RU | | | C | | | | |
| 請求日の変更 | | RU | | | | | | | |
| 赤伝 | RU ※2 | CRU | | | CR | | | | |
| 訂正 | RU ※2 | CRU | | | CR | | | | |
| 出荷の取消 | RU ※2 | RU | | | | | | | |
| 請求締め | | RU | CRU | RU | CR ※3 | | R | | R |
| 締めの取消 | | RU | RU | RU | CR ※3 | | | | |
| 入金の登録 | | | | C | C | CR | R | | |
| 入金の取消 | | | | CRU | CR | | | | |

- ※1 検収基準の得意先は、出荷では仕訳を作らず、検収のときに作る
- ※2 受注から出荷した伝票だけ（受注残を戻す）
- ※3 消費税の調整額があるときだけ

このほかに、勘定科目（仕訳を作る操作）、区分（直接売上、受注、入金）、社員・部署（受注、直接売上の担当者）、休日（請求締め）を参照します。

### マスタと設定

| 操作 | 得意先 | 納入先 | 商品 | 販売単位 | 単位 | 区分 | 部署 | 社員 | 休日 | 会社 | 印影 | 部署の権限 | 社員の権限 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 得意先の管理 | CRU | | | | | | | | | | | | |
| 納入先の管理 | R | CRU | | | | | | | | | | | |
| 商品の管理 | | | CRU | CRUD | R | | | | | | | | |
| 単位の管理 | | | | | CRU | | | | | | | | |
| 区分の管理 | | | | | | CRU | | | | | | | |
| 部署の管理 | | | | | | | CRU | R | | | | | |
| 社員の管理 | | | | | | | R | CRU | | | | | |
| 休日の管理 | | | | | | | | | CRUD | | | | |
| 会社の管理 | | | | | | | | | | CRU | | | |
| 社印の登録・削除 | | | | | | | | | | RU | CRD | | |
| 自分の担当者印 | | | | | | | | RU | | | CRD | | |
| 部署の権限設定 | | | | | | | R | | | | | CRU | |
| 社員の権限設定 | | | | | | | R | R | | | | R | CRUD |

多くのマスタは行を削除せず、「無効」にします（表では U）。

### 照会だけの機能

| 機能 | 参照するテーブル |
|---|---|
| 仕訳・総勘定元帳・得意先元帳・試算表 | 仕訳、勘定科目、会社、得意先 |
| 納品書 PDF | 売上伝票、受注、得意先、商品、会社、社員、印影 |
| 請求書 PDF | 請求書、売上伝票、入金、得意先、会社、社員、印影 |
| 取引状況（残高）の表示 | 得意先、請求書、売上伝票、入金、仕訳、勘定科目 |
