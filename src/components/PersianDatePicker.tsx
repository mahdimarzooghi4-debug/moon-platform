import { useId, useRef, useState } from "react";
import "./persian-date-picker.css";

const dayMs = 86_400_000;
const longDate = new Intl.DateTimeFormat("fa-IR-u-ca-persian-nu-arabext", { dateStyle: "long", timeZone: "UTC" });
const monthTitle = new Intl.DateTimeFormat("fa-IR-u-ca-persian-nu-arabext", { month: "long", year: "numeric", timeZone: "UTC" });
const dayNumber = new Intl.DateTimeFormat("en-US-u-ca-persian-nu-latn", { day: "numeric", timeZone: "UTC" });
const digits = new Intl.NumberFormat("fa-IR-u-nu-arabext");
const weekdays = ["شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه"];

function firstOfMonth(time: number) {
  return time - (Number(dayNumber.format(time)) - 1) * dayMs;
}

function isoDay(time: number) {
  return new Date(time).toISOString().slice(0, 10);
}

type Props = {
  id?: string;
  label: string;
  value: string;
  min?: string;
  max?: string;
  invalid?: boolean;
  disabled?: boolean;
  onChange: (date: string) => void;
};

export function PersianDatePicker({ id, label, value, min, max, invalid, disabled, onChange }: Props) {
  const panel = useId();
  const fieldId = id ?? panel + "-trigger";
  const trigger = useRef<HTMLButtonElement>(null);
  const [month, setMonth] = useState<number | null>(null);
  const next = month === null ? null : firstOfMonth(month + 32 * dayMs);
  const leadingDays = month === null ? 0 : (new Date(month).getUTCDay() + 1) % 7;

  function close() {
    setMonth(null);
    trigger.current?.focus();
  }

  return <div className="startup-persian-date" onKeyDown={event => {
    if (event.key === "Escape" && month !== null) {
      event.preventDefault();
      close();
    }
  }}>
    <button ref={trigger} id={fieldId} type="button" className="startup-date-trigger" aria-expanded={month !== null}
      aria-controls={month !== null ? panel : undefined} aria-invalid={invalid} disabled={disabled}
      aria-label={label + "، " + (value ? longDate.format(Date.parse(value)) : "انتخاب تاریخ")}
      onClick={() => setMonth(month === null ? firstOfMonth(Date.parse(value || min || new Date().toISOString().slice(0, 10))) : null)}>
      {value ? longDate.format(Date.parse(value)) : "انتخاب از تقویم شمسی"}
    </button>
    {month !== null && next !== null && <div id={panel} className="startup-date-calendar" dir="rtl" aria-label="تقویم شمسی">
      <div className="startup-date-calendar-header">
        <button type="button" aria-label="ماه قبل" disabled={Boolean(min && isoDay(month) <= min)}
          onClick={() => setMonth(firstOfMonth(month - dayMs))}>‹</button>
        <strong aria-live="polite">{monthTitle.format(month)}</strong>
        <button type="button" aria-label="ماه بعد" disabled={Boolean(max && isoDay(next) > max)}
          onClick={() => setMonth(next)}>›</button>
      </div>
      <div className="startup-date-calendar-grid">
        {weekdays.map(name => <span key={name} title={name}>{name.slice(0, 1)}</span>)}
        {Array.from({ length: leadingDays }, (_, index) => <span key={"empty-" + index} aria-hidden="true" />)}
        {Array.from({ length: Math.round((next - month) / dayMs) }, (_, index) => {
          const time = month + index * dayMs;
          const day = isoDay(time);
          return <button key={day} type="button" aria-label={longDate.format(time)} aria-pressed={day === value}
            disabled={Boolean(min && day < min) || Boolean(max && day > max)}
            onClick={() => { onChange(day); close(); }}>{digits.format(index + 1)}</button>;
        })}
      </div>
      {value && <button className="aineh-action" type="button" onClick={() => { onChange(""); close(); }}>پاک کردن تاریخ</button>}
    </div>}
  </div>;
}
