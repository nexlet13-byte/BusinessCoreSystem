import { useState, type FormEvent } from 'react'
import type { DateRange } from '../api/types'
import { isValidRange } from '../format'

/** `PeriodForm` の引数。 */
interface PeriodFormProps {
  /** いま表示している期間。 */
  readonly value: DateRange
  /** 「表示」を押したとき、期間が正しければ呼ばれる。 */
  readonly onSubmit: (range: DateRange) => void
}

/** 売上日の期間を入力するフォーム。開始が終了より後のときは、送らずにメッセージを出す。 */
export function PeriodForm({ value, onSubmit }: PeriodFormProps) {
  const [draft, setDraft] = useState<DateRange>(value)
  const [message, setMessage] = useState('')

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!isValidRange(draft)) {
      setMessage('売上日の開始は、終了以前の日付にしてください。')
      return
    }
    setMessage('')
    onSubmit(draft)
  }

  return (
    <form className="dashboard-period" onSubmit={submit}>
      <label>
        売上日（開始）
        <input
          type="date"
          value={draft.from}
          onChange={(event) => {
            setDraft({ ...draft, from: event.target.value })
          }}
        />
      </label>
      <label>
        売上日（終了）
        <input
          type="date"
          value={draft.to}
          onChange={(event) => {
            setDraft({ ...draft, to: event.target.value })
          }}
        />
      </label>
      <button type="submit">表示</button>
      {message !== '' && (
        <p role="alert" className="dashboard-error">
          {message}
        </p>
      )}
    </form>
  )
}
