import {
    initAskAi,
    safeHref,
    rateLimitMessage,
    renderAnswer,
    splitReferences,
    streamAnswer,
    type AskAiStream,
} from './ask-ai'
import type { Mock } from 'vitest'

vi.mock('../config', () => ({
    config: {
        buildType: 'assembler',
        apiBasePath: '/docs/_api',
        rootPath: '/docs',
    },
}))

const markup = `
<button data-ask-ai-open="a" hidden>Ask AI</button>
<dialog id="a" data-ask-ai>
  <button data-ask-ai-new></button>
  <div data-ask-ai-intro><p data-ask-ai-description></p><ul data-ask-ai-suggestions></ul></div>
  <ol data-ask-ai-messages></ol>
  <form data-ask-ai-form>
    <textarea data-ask-ai-input></textarea>
    <button type="submit" data-ask-ai-send>Send</button>
    <button type="button" data-ask-ai-stop hidden>Stop</button>
  </form>
  <template data-ask-ai-message><li><p class="ask-ai__author"></p><div class="ask-ai__text"></div></li></template>
</dialog>`

const flush = () => new Promise((r) => setTimeout(r, 0))

function setup(stream: AskAiStream) {
    document.body.innerHTML = markup
    const dialog = document.getElementById('a') as HTMLDialogElement
    // jsdom has no dialog behaviour: these stand in for the open state and the close event.
    dialog.show = vi.fn(function (this: HTMLDialogElement) {
        this.setAttribute('open', '')
    })
    dialog.showModal = vi.fn()
    dialog.close = vi.fn(function (this: HTMLDialogElement) {
        this.removeAttribute('open')
        this.dispatchEvent(new Event('close'))
    })
    initAskAi(document, stream)
    return dialog
}

const submit = (text: string) => {
    const input = document.querySelector<HTMLTextAreaElement>(
        '[data-ask-ai-input]'
    )!
    input.value = text
    document
        .querySelector<HTMLFormElement>('[data-ask-ai-form]')!
        .dispatchEvent(new Event('submit', { cancelable: true }))
}

describe('ask ai', () => {
    beforeEach(() => sessionStorage.clear())

    it('reveals the trigger and opens the panel', () => {
        const dialog = setup(async () => undefined)
        const trigger =
            document.querySelector<HTMLButtonElement>('[data-ask-ai-open]')!

        expect(trigger.hidden).toBe(false)
        trigger.click()
        expect(dialog.show).toHaveBeenCalled()
        expect(dialog.showModal).not.toHaveBeenCalled()
        expect(document.activeElement).toBe(
            document.querySelector('[data-ask-ai-input]')
        )
    })

    it('closes on Escape and puts focus back on the trigger', () => {
        const dialog = setup(async () => undefined)
        const trigger =
            document.querySelector<HTMLButtonElement>('[data-ask-ai-open]')!
        trigger.click()
        const input = document.querySelector<HTMLTextAreaElement>(
            '[data-ask-ai-input]'
        )!

        const event = new KeyboardEvent('keydown', {
            key: 'Escape',
            bubbles: true,
            cancelable: true,
        })
        input.dispatchEvent(event)

        expect(dialog.close).toHaveBeenCalled()
        expect(dialog.hasAttribute('open')).toBe(false)
        expect(document.activeElement).toBe(trigger)
    })

    it('does not close when the page behind it is used', () => {
        const dialog = setup(async () => undefined)
        document.querySelector<HTMLButtonElement>('[data-ask-ai-open]')!.click()

        dialog.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        document.body.dispatchEvent(
            new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })
        )

        expect(dialog.close).not.toHaveBeenCalled()
    })

    it('offers suggestions that ask the question', async () => {
        const seen: string[] = []
        setup(async (request) => void seen.push(request.message))

        expect(
            document.querySelectorAll('.ask-ai__suggestion').length
        ).toBeGreaterThan(0)
        document
            .querySelector<HTMLButtonElement>('.ask-ai__suggestion')!
            .click()
        await flush()

        expect(seen).toHaveLength(1)
    })

    it('streams an answer, keeps the conversation id, and hides the intro', async () => {
        const requests: Array<{
            message: string
            conversationId: string | null
        }> = []
        setup(async (request) => {
            requests.push({
                message: request.message,
                conversationId: request.conversationId,
            })
            request.onEvent({
                type: 'conversation_start',
                conversationId: 'c1',
            })
            request.onEvent({
                type: 'message_chunk',
                content: 'Use **a data stream**',
            })
            request.onEvent({
                type: 'message_complete',
                fullContent: 'Use **a data stream**.',
            })
        })

        submit('How do I index logs?')
        await flush()
        submit('And metrics?')
        await flush()

        const messages = document.querySelectorAll('[data-ask-ai-messages] li')
        expect(messages).toHaveLength(4)
        expect(messages[1].querySelector('strong')!.textContent).toBe(
            'a data stream'
        )
        expect(requests[1].conversationId).toBe('c1')
        expect(
            document.querySelector<HTMLElement>('[data-ask-ai-intro]')!.hidden
        ).toBe(true)
    })

    it('shows an error from the stream', async () => {
        setup(async (request) =>
            request.onEvent({ type: 'error', message: 'Rate limited' })
        )

        submit('hello')
        await flush()

        const answer = document.querySelector<HTMLElement>(
            '[data-role="assistant"]'
        )!
        expect(answer.dataset.state).toBe('error')
        expect(answer.textContent).toContain('Rate limited')
    })

    it('starts a new chat', async () => {
        setup(async (request) =>
            request.onEvent({ type: 'message_complete', fullContent: 'ok' })
        )
        submit('hello')
        await flush()

        document.querySelector<HTMLButtonElement>('[data-ask-ai-new]')!.click()

        expect(
            document.querySelectorAll('[data-ask-ai-messages] li')
        ).toHaveLength(0)
        expect(
            document.querySelector<HTMLElement>('[data-ask-ai-intro]')!.hidden
        ).toBe(false)
    })

    it('sanitizes the rendered answer', () => {
        expect(renderAnswer('<img src=x onerror=alert(1)>hi')).not.toContain(
            'onerror'
        )
    })
})

describe('rate limits', () => {
    it('says how long to wait when the server says', () => {
        expect(rateLimitMessage('30')).toContain('30 seconds')
        expect(rateLimitMessage(null)).toContain('in a moment')
    })
})

describe('single answers', () => {
    it('reports text as it arrives and failures once', async () => {
        const texts: string[] = []
        const failures: string[] = []
        await streamAnswer(
            'q',
            new AbortController().signal,
            (text) => texts.push(text),
            (message) => failures.push(message),
            async (request) => {
                request.onEvent({ type: 'message_chunk', content: 'a' })
                request.onEvent({ type: 'message_chunk', content: 'b' })
                request.onEvent({ type: 'error', message: 'nope' })
            }
        )

        expect(texts).toEqual(['a', 'ab'])
        expect(failures).toEqual(['nope'])
    })
})

describe('conversation history', () => {
    beforeEach(() => sessionStorage.clear())

    it('remembers the conversation across pages and clears it on a new chat', async () => {
        setup(async (request) => {
            request.onEvent({
                type: 'conversation_start',
                conversationId: 'c9',
            })
            request.onEvent({
                type: 'message_complete',
                fullContent: 'Use **a data stream**.',
            })
        })
        submit('How do I index logs?')
        await flush()

        // A new page brings a new dialog; it restores what was said.
        setup(async () => undefined)

        const messages = document.querySelectorAll('[data-ask-ai-messages] li')
        expect(messages).toHaveLength(2)
        expect(messages[1].querySelector('strong')!.textContent).toBe(
            'a data stream'
        )
        expect(
            document.querySelector<HTMLElement>('[data-ask-ai-intro]')!.hidden
        ).toBe(true)

        document.querySelector<HTMLButtonElement>('[data-ask-ai-new]')!.click()
        expect(sessionStorage.getItem('ask-ai-conversation')).toBeNull()
    })
})

describe('references and feedback', () => {
    beforeEach(() => sessionStorage.clear())

    it('splits references from the answer and hides an unfinished block', () => {
        const done = splitReferences(
            'Answer\n<!--REFERENCES [{"url":"/a","title":"A","description":"d"}] -->'
        )
        expect(done.main).toBe('Answer')
        expect(done.references).toEqual([
            { url: '/a', title: 'A', description: 'd' },
        ])

        expect(splitReferences('Answer <!--REFERENCES [{"url"')).toEqual({
            main: 'Answer',
            references: [],
        })
        expect(
            splitReferences('Answer <!--REFERENCES nope -->').references
        ).toEqual([])
    })

    it('lists references as links and sends a reaction once', async () => {
        global.fetch = vi
            .fn()
            .mockResolvedValue({ ok: true }) as unknown as typeof fetch
        setup(async (request) => {
            request.onEvent({
                type: 'conversation_start',
                conversationId: 'c1',
            })
            request.onEvent({
                type: 'message_complete',
                fullContent:
                    'Use a data stream.\n<!--REFERENCES [{"url":"/ds","title":"Data streams","description":""}] -->',
            })
        })
        submit('How do I index logs?')
        await flush()

        expect(
            document
                .querySelector('.ask-ai__references a')!
                .getAttribute('href')
        ).toBe('/ds')
        const [up] = Array.from(
            document.querySelectorAll<HTMLButtonElement>('.ask-ai__reaction')
        )
        up.click()
        up.click()

        expect(up.getAttribute('aria-pressed')).toBe('true')
        expect(global.fetch).toHaveBeenCalledTimes(1)
        expect(
            JSON.parse((global.fetch as Mock).mock.calls[0][1].body).reaction
        ).toBe('thumbsUp')
    })
    it('links only http(s) and site-relative references', async () => {
        setup(async (request) => {
            request.onEvent({
                type: 'message_complete',
                fullContent:
                    'Answer.\n<!--REFERENCES [{"url":"javascript:alert(1)","title":"Bad"},{"url":"https://example.dev/a","title":"Good"}] -->',
            })
        })
        submit('question')
        await flush()

        const links = Array.from(
            document.querySelectorAll('.ask-ai__references a')
        )
        expect(links.map((a) => a.getAttribute('href'))).toEqual([
            'https://example.dev/a',
        ])
        expect(
            document.querySelector('.ask-ai__references')!.textContent
        ).toContain('Bad')
        expect(safeHref('/docs/a')).toBe('/docs/a')
        expect(safeHref('data:text/html,<script>1</script>')).toBeNull()
        expect(safeHref('JaVaScRiPt:alert(1)')).toBeNull()
    })

    it('restores a saved answer with its references and reaction controls', async () => {
        const stream: AskAiStream = async (request) => {
            request.onEvent({
                type: 'conversation_start',
                conversationId: 'c1',
            })
            request.onEvent({
                type: 'message_complete',
                fullContent:
                    'Use a data stream.\n<!--REFERENCES [{"url":"/ds","title":"Data streams","description":""}] -->',
            })
        }
        setup(stream)
        submit('How do I index logs?')
        await flush()

        setup(stream)

        expect(document.querySelectorAll('.ask-ai__references a')).toHaveLength(
            1
        )
        expect(document.querySelectorAll('.ask-ai__reaction')).toHaveLength(2)
        expect(
            document.querySelector('.ask-ai__text')!.innerHTML
        ).not.toContain('REFERENCES')
    })

    it('does not bring an answer back after New chat clears the conversation', async () => {
        let release: () => void = () => undefined
        const gate = new Promise<void>((resolve) => (release = resolve))
        setup(async (request) => {
            await gate
            request.onEvent({
                type: 'message_complete',
                fullContent: 'A late answer.',
            })
        })
        submit('question')
        document.querySelector<HTMLButtonElement>('[data-ask-ai-new]')!.click()
        release()
        await flush()

        const stored = sessionStorage.getItem('ask-ai-conversation')
        expect(
            stored === null || JSON.parse(stored).messages.length === 0
        ).toBe(true)
        expect(
            document.querySelectorAll('[data-ask-ai-messages] li')
        ).toHaveLength(0)
    })
})
