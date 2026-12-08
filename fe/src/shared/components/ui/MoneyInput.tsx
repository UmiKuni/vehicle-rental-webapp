import { forwardRef } from 'react'
import type { InputHTMLAttributes } from 'react'
import { cn } from '@/shared/utils'

interface MoneyInputProps extends Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'value' | 'onChange'> {
  value: string | number | undefined
  onValueChange: (value: string) => void
}

function groupThousands(digits: string) {
  return digits.replace(/\B(?=(\d{3})+(?!\d))/g, '.')
}

function caretAfterDigits(value: string, digitCount: number) {
  if (digitCount === 0) return 0
  let seen = 0
  for (let index = 0; index < value.length; index += 1) {
    if (/\d/.test(value[index])) seen += 1
    if (seen === digitCount) return index + 1
  }
  return value.length
}

const MoneyInput = forwardRef<HTMLInputElement, MoneyInputProps>(
  ({ className, value, onValueChange, ...props }, forwardedRef) => {
    const digits = String(value ?? '').replace(/\D/g, '')
    const assignRef = (node: HTMLInputElement | null) => {
      if (typeof forwardedRef === 'function') forwardedRef(node)
      else if (forwardedRef) forwardedRef.current = node
    }

    return (
      <input
        {...props}
        ref={assignRef}
        type="text"
        inputMode="numeric"
        value={groupThousands(digits)}
        onChange={(event) => {
          const input = event.currentTarget
          const rawValue = input.value
          const digitCountBeforeCaret = rawValue.slice(0, input.selectionStart ?? rawValue.length).replace(/\D/g, '').length
          const nextDigits = rawValue.replace(/\D/g, '')
          onValueChange(nextDigits)

          requestAnimationFrame(() => {
            if (document.activeElement === input) {
              const nextValue = groupThousands(nextDigits)
              const caret = caretAfterDigits(nextValue, digitCountBeforeCaret)
              input.setSelectionRange(caret, caret)
            }
          })
        }}
        className={cn('tabular-nums', className)}
      />
    )
  },
)

MoneyInput.displayName = 'MoneyInput'

export { MoneyInput }
