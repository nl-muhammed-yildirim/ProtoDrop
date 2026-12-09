// @vitest-environment jsdom
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'

import en from '../../core/i18n/locales/en.json'
import ErrorScreen from './ErrorScreen'

describe('ErrorScreen — 500 instantiation (FR-013-2)', () => {
  it('renders title + Try again + Ref line with raw 8-hex correlationId', () => {
    const html = renderToStaticMarkup(
      <ErrorScreen
        titleKey="somethingWrongTitle"
        actionLabelKey="tryAgain"
        onAction={() => {}}
        correlationId="a1b2c3d4"
      />
    )
    expect(html).toContain('Something went wrong.')
    expect(html).toContain('Try again')
    expect(html).toContain('Ref: a1b2c3d4')
  })
})

describe('ErrorScreen — SPA 404 instantiation (FR-013-5)', () => {
  it('renders copy + Go to home and NO ref line', () => {
    const html = renderToStaticMarkup(
      <ErrorScreen
        titleKey="notFoundTitle"
        actionLabelKey="goHome"
        onAction={() => {}}
      />
    )
    expect(html).toContain('Oops — this page moved.')
    expect(html).toContain('Go to home')
    // No correlationId → no Ref line.
    expect(html).not.toContain('Ref:')
  })
})

describe('T-063-04-02 layout (AC-063-4.1/4.2)', () => {
  const render = (props: Partial<React.ComponentProps<typeof ErrorScreen>> & Pick<React.ComponentProps<typeof ErrorScreen>, 'titleKey' | 'actionLabelKey'>) => {
    const host = document.createElement('div')
    host.innerHTML = renderToStaticMarkup(<ErrorScreen onAction={() => {}} {...props} />)
    return host
  }

  it.each([
    { titleKey: 'somethingWrongTitle', actionLabelKey: 'tryAgain', sub: en['error.explanation.somethingWrong'] },
    { titleKey: 'notFoundTitle', actionLabelKey: 'goHome', sub: en['error.explanation.notFound'] },
    { titleKey: 'rateLimitedTitle', actionLabelKey: 'tryAgain', sub: en['error.hint.rateLimited'] },
  ] as const)('$titleKey: one heading, one explanation, one action in the card', ({ titleKey, actionLabelKey, sub }) => {
    const host = render({ titleKey, actionLabelKey })
    const card = host.querySelector('.es-card')
    expect(card).not.toBeNull()
    expect(host.querySelectorAll('h1')).toHaveLength(1)
    expect(host.querySelectorAll('.es-sub')).toHaveLength(1)
    expect(host.querySelectorAll('button.btn-primary')).toHaveLength(1)
    expect(card!.querySelectorAll('h1, .es-sub, button.btn-primary')).toHaveLength(3)
    expect(host.querySelector('.es-sub')!.textContent).toBe(sub)
    expect(host.querySelector('.es-hint')).toBeNull()
  })

  it('AC-063-4.2: the rate limited screen shows the reference', () => {
    const host = render({ titleKey: 'rateLimitedTitle', actionLabelKey: 'tryAgain', correlationId: '8f31c02a' })
    expect(host.querySelector('.es-ref')!.textContent).toContain('8f31c02a')
  })

  it('the SPA 404 without a correlation id has no reference line', () => {
    const host = render({ titleKey: 'notFoundTitle', actionLabelKey: 'goHome' })
    expect(host.querySelector('.es-ref')).toBeNull()
  })
})
