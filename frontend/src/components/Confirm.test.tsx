import { act, fireEvent, render, screen } from '@testing-library/react'
import { expect, it } from 'vitest'
import { ConfirmHost } from './Confirm'
import { confirmAction } from './confirmAction'

const ask = async (button: string) => {
  let answer!: Promise<boolean>
  act(() => {
    answer = confirmAction({ title: 'Delete File', message: 'Sure?', confirmLabel: 'Delete' })
  })
  fireEvent.click(screen.getByText(button, { selector: 'button' }))
  return answer
}

it('answers with the button that was clicked', async () => {
  render(<ConfirmHost />)
  expect(await ask('Delete')).toBe(true)
  expect(await ask('Cancel')).toBe(false)
  expect(screen.queryByText('Sure?')).toBeNull()
})

it('never confirms when nothing can show the question', async () => {
  expect(await confirmAction({ title: '', message: '', confirmLabel: '' })).toBe(false)
})
