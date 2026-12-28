import { config } from '../config'
import { initFeedback } from './feedback'
import type { Mock } from 'vitest'

const widget = `
<section data-feedback hidden data-feedback-page-url="/docs/page" data-feedback-page-title="Page" data-feedback-api="/docs/_api/v1/page-feedback" data-feedback-reason-version="2">
  <div data-feedback-prompt>
    <button type="button" data-feedback-reaction="thumbsUp" aria-pressed="false">Yes</button>
    <button type="button" data-feedback-reaction="thumbsDown" aria-pressed="false">No</button>
  </div>
  <form data-feedback-form hidden>
    <fieldset data-feedback-reasons="thumbsUp" hidden>
      <input type="checkbox" value="accurate" data-feedback-reason>
      <input type="checkbox" value="easyToFind" data-feedback-reason>
    </fieldset>
    <fieldset data-feedback-reasons="thumbsDown" hidden>
      <input type="checkbox" value="outOfDate" data-feedback-reason>
    </fieldset>
    <textarea data-feedback-comment></textarea>
    <span data-feedback-count></span>
    <button type="submit" data-feedback-submit disabled>Submit</button>
    <p data-feedback-error hidden>error</p>
  </form>
  <p data-feedback-thanks hidden>Thanks</p>
</section>`

const feedbackKey = '00000000-0000-4000-8000-000000000002'

const $ = <T extends Element>(selector: string) =>
    document.querySelector<T>(selector)!
const click = (selector: string) => $<HTMLElement>(selector).click()
const check = (value: string) => {
    const box = $<HTMLInputElement>(`[value="${value}"]`)
    box.checked = true
    box.dispatchEvent(new Event('change', { bubbles: true }))
}
const submit = () =>
    $<HTMLFormElement>('[data-feedback-form]').dispatchEvent(
        new Event('submit', { cancelable: true, bubbles: true })
    )

describe('initFeedback', () => {
    let fetchMock: Mock

    beforeEach(() => {
        vi.useFakeTimers()
        sessionStorage.clear()
        const ids = ['feedback-1']
        fetchMock = vi.fn(async () => ({ ok: true, status: 200 }))
        global.fetch = fetchMock as unknown as typeof fetch
        Object.defineProperty(globalThis, 'crypto', {
            value: { randomUUID: () => ids.shift() ?? feedbackKey },
            configurable: true,
        })
        document.body.innerHTML = widget
        initFeedback()
    })

    afterEach(() => {
        vi.useRealTimers()
        delete config.wafIntegrationUrl
        delete window.AwsWafIntegration
    })

    it('reveals the widget once the script runs', () => {
        expect($<HTMLElement>('[data-feedback]').hidden).toBe(false)
    })

    it('shows only the reasons that match the reaction', () => {
        click('[data-feedback-reaction="thumbsUp"]')

        expect($<HTMLElement>('[data-feedback-form]').hidden).toBe(false)
        expect(
            $<HTMLElement>('[data-feedback-reasons="thumbsUp"]').hidden
        ).toBe(false)
        expect(
            $<HTMLElement>('[data-feedback-reasons="thumbsDown"]').hidden
        ).toBe(true)
        expect(
            $('[data-feedback-reaction="thumbsUp"]').getAttribute(
                'aria-pressed'
            )
        ).toBe('true')
    })

    it('clears reasons that belong to the other reaction', () => {
        click('[data-feedback-reaction="thumbsUp"]')
        check('accurate')
        click('[data-feedback-reaction="thumbsDown"]')

        expect($<HTMLInputElement>('[value="accurate"]').checked).toBe(false)
    })

    it('enables submit only once a reason is chosen', () => {
        click('[data-feedback-reaction="thumbsUp"]')
        expect($<HTMLButtonElement>('[data-feedback-submit]').disabled).toBe(
            true
        )

        check('accurate')

        expect($<HTMLButtonElement>('[data-feedback-submit]').disabled).toBe(
            false
        )
    })

    it('saves the reaction alone after a short pause, and only the last one', async () => {
        click('[data-feedback-reaction="thumbsUp"]')
        click('[data-feedback-reaction="thumbsDown"]')
        await vi.advanceTimersByTimeAsync(450)

        expect(fetchMock).toHaveBeenCalledTimes(1)
        const [url, init] = fetchMock.mock.calls[0]
        expect(url).toBe('/docs/_api/v1/page-feedback/feedback-1')
        expect(JSON.parse(init.body)).toEqual({
            pageUrl: '/docs/page',
            pageTitle: 'Page',
            reaction: 'thumbsDown',
            feedbackKey,
        })
    })

    it('sends no key for a draft saved before keys existed', async () => {
        sessionStorage.setItem(
            'docs-page-feedback:/docs/page',
            JSON.stringify({
                feedbackId: 'saved-id',
                reaction: 'thumbsDown',
                reasons: ['outOfDate'],
                comment: '',
            })
        )
        document.body.innerHTML = widget
        initFeedback()
        submit()
        await vi.advanceTimersByTimeAsync(450)

        expect(fetchMock).toHaveBeenCalledTimes(1)
        const [url, init] = fetchMock.mock.calls[0]
        expect(url).toBe('/docs/_api/v1/page-feedback/saved-id')
        expect(JSON.parse(init.body)).not.toHaveProperty('feedbackKey')
    })

    it('sends the request through the AWS WAF SDK when one is configured', async () => {
        config.wafIntegrationUrl = 'https://waf.example/jsapi.js'
        const wafFetch = vi.fn(async () => ({ ok: true, status: 204 }))
        window.AwsWafIntegration = {
            fetch: wafFetch as unknown as typeof fetch,
            getToken: vi.fn(async () => 'token'),
        }

        click('[data-feedback-reaction="thumbsUp"]')
        await vi.advanceTimersByTimeAsync(450)

        expect(wafFetch).toHaveBeenCalledTimes(1)
        expect(fetchMock).not.toHaveBeenCalled()
    })

    it('sends the reasons, the version and the trimmed comment, then says thanks', async () => {
        click('[data-feedback-reaction="thumbsUp"]')
        check('accurate')
        $<HTMLTextAreaElement>('[data-feedback-comment]').value = '  great  '
        $<HTMLTextAreaElement>('[data-feedback-comment]').dispatchEvent(
            new Event('input', { bubbles: true })
        )
        submit()
        await vi.advanceTimersByTimeAsync(450)

        expect(
            JSON.parse(
                fetchMock.mock.calls[fetchMock.mock.calls.length - 1][1].body
            )
        ).toEqual({
            pageUrl: '/docs/page',
            pageTitle: 'Page',
            reaction: 'thumbsUp',
            reasons: ['accurate'],
            reasonSetVersion: 2,
            comment: 'great',
            feedbackKey,
        })
        expect($<HTMLElement>('[data-feedback-thanks]').hidden).toBe(false)
        expect($<HTMLElement>('[data-feedback-form]').hidden).toBe(true)
        expect(
            sessionStorage.getItem('docs-page-feedback:/docs/page')
        ).toBeNull()
    })

    it('shows an error and offers a retry when saving fails', async () => {
        click('[data-feedback-reaction="thumbsUp"]')
        check('accurate')
        fetchMock.mockImplementation(async () => ({ ok: false, status: 500 }))
        submit()
        await vi.advanceTimersByTimeAsync(450)

        expect($<HTMLElement>('[data-feedback-error]').hidden).toBe(false)
        expect($<HTMLButtonElement>('[data-feedback-submit]').textContent).toBe(
            'Try again'
        )
        expect($<HTMLElement>('[data-feedback-thanks]').hidden).toBe(true)
    })

    it('counts the comment length', () => {
        click('[data-feedback-reaction="thumbsUp"]')
        $<HTMLTextAreaElement>('[data-feedback-comment]').value = 'hello'
        $<HTMLTextAreaElement>('[data-feedback-comment]').dispatchEvent(
            new Event('input', { bubbles: true })
        )

        expect($('[data-feedback-count]').textContent).toBe('5/2000')
    })

    it('restores an unfinished draft', () => {
        sessionStorage.setItem(
            'docs-page-feedback:/docs/page',
            JSON.stringify({
                feedbackId: 'saved-id',
                reaction: 'thumbsDown',
                reasons: ['outOfDate', 'bogus'],
                comment: 'old',
            })
        )
        document.body.innerHTML = widget
        initFeedback()

        expect(
            $('[data-feedback-reaction="thumbsDown"]').getAttribute(
                'aria-pressed'
            )
        ).toBe('true')
        expect($<HTMLInputElement>('[value="outOfDate"]').checked).toBe(true)
        expect($<HTMLTextAreaElement>('[data-feedback-comment]').value).toBe(
            'old'
        )
    })

    it('binds each widget once', () => {
        initFeedback()
        click('[data-feedback-reaction="thumbsUp"]')

        expect(
            $('[data-feedback-reaction="thumbsUp"]').getAttribute(
                'aria-pressed'
            )
        ).toBe('true')
    })
})

describe('initFeedback in the right rail', () => {
    let shown: HTMLElement[]

    beforeEach(() => {
        sessionStorage.clear()
        shown = []
        global.fetch = vi.fn(async () => ({
            ok: true,
            status: 200,
        })) as unknown as typeof fetch
        Object.defineProperty(globalThis, 'crypto', {
            value: { randomUUID: () => feedbackKey },
            configurable: true,
        })
        window.matchMedia = ((query: string) => ({
            matches: false,
            media: query,
        })) as typeof window.matchMedia
        HTMLElement.prototype.showPopover = function (this: HTMLElement) {
            shown.push(this)
        }
        HTMLElement.prototype.hidePopover = vi.fn()
        document.body.innerHTML = `<aside class="layout__rail">${widget
            .replace(
                '<div data-feedback-prompt>',
                '<div data-feedback-prompt><span class="feedback__choices">'
            )
            .replace('</div>\n  <form', '</span></div>\n  <form')}</aside>`
        initFeedback()
    })

    afterEach(() => {
        delete (HTMLElement.prototype as Partial<HTMLElement>).showPopover
        delete (HTMLElement.prototype as Partial<HTMLElement>).hidePopover
    })

    it('shows the form as a popover beside the thumbs, not in line', () => {
        const form = $<HTMLElement>('[data-feedback-form]')
        expect(form.getAttribute('popover')).toBe('auto')
        expect(shown).toEqual([])

        click('[data-feedback-reaction="thumbsDown"]')

        expect(shown).toEqual([form])
        expect(form.dataset.placement).toBe('left-end')
        expect(form.dataset.anchor).toBe($('[data-feedback]').id)
        expect(form.hidden).toBe(false)
    })

    it('opens the panel again when the reader presses the same thumb', () => {
        const form = $<HTMLElement>('[data-feedback-form]')
        click('[data-feedback-reaction="thumbsDown"]')
        form.matches = () => false
        click('[data-feedback-reaction="thumbsDown"]')

        expect(shown).toEqual([form, form])
    })

    it('leaves a restored draft closed until the reader opens it', () => {
        sessionStorage.setItem(
            'docs-page-feedback:/docs/page',
            JSON.stringify({
                feedbackId: 'feedback-1',
                feedbackKey,
                reaction: 'thumbsDown',
                reasons: ['outOfDate'],
                comment: '',
            })
        )
        document.body.innerHTML = `<aside class="layout__rail">${widget}</aside>`
        initFeedback()

        expect(shown).toEqual([])
    })
})
