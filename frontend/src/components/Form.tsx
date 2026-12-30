import type {
  InputHTMLAttributes,
  ReactNode,
  SelectHTMLAttributes,
  TextareaHTMLAttributes,
} from 'react'
import { useId } from 'react'
import styles from './Form.module.css'

/** Arr-style form row: label on the left, control and help text on the right. */
export function FormGroup({
  label,
  help,
  error,
  children,
}: {
  label: string
  help?: ReactNode
  error?: string
  children: (id: string) => ReactNode
}) {
  const id = useId()
  return (
    <div className={styles.group}>
      <label htmlFor={id} className={styles.label}>
        {label}
      </label>
      <div className={styles.control}>
        {children(id)}
        {error && <div className={styles.error}>{error}</div>}
        {help && <div className={styles.help}>{help}</div>}
      </div>
    </div>
  )
}

export function TextInput({ className, ...props }: InputHTMLAttributes<HTMLInputElement>) {
  return <input className={[styles.input, className].filter(Boolean).join(' ')} {...props} />
}

export function TextArea({ className, ...props }: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return <textarea className={[styles.input, className].filter(Boolean).join(' ')} {...props} />
}

export function SelectInput({ className, ...props }: SelectHTMLAttributes<HTMLSelectElement>) {
  return <select className={[styles.input, className].filter(Boolean).join(' ')} {...props} />
}

export function CheckInput({
  label,
  ...props
}: InputHTMLAttributes<HTMLInputElement> & { label: string }) {
  return (
    <label className={styles.check}>
      <input type="checkbox" {...props} />
      {label}
    </label>
  )
}

export function DescriptionList({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className={styles.dl}>
      {items.map(([term, value]) => (
        <div key={term} className={styles.row}>
          <dt>{term}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  )
}
