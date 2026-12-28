import { initCopyButtons, initCopyPage, initCopyText } from './copy'

const block = `
<figure class="code-block">
    <figcaption><span>JSON</span><button hidden data-copy type="button">Copy</button></figcaption>
    <pre><code>line one<span class="code-callout" data-index="1"></span>
line two
</code></pre>
</figure>`

describe('initCopyButtons', () => {
    let written: string[]

    beforeEach(() => {
        written = []
        Object.assign(navigator, {
            clipboard: {
                writeText: vi.fn(
                    async (text: string) => void written.push(text)
                ),
            },
        })
        document.body.innerHTML = block
    })

    it('reveals the button and copies the code without callouts', async () => {
        initCopyButtons()
        const button = document.querySelector<HTMLButtonElement>('[data-copy]')!

        expect(button.hidden).toBe(false)
        button.click()
        await Promise.resolve()

        expect(written).toEqual(['line one\nline two'])
    })

    it('marks the button as copied', async () => {
        initCopyButtons()
        const button = document.querySelector<HTMLButtonElement>('[data-copy]')!

        button.click()
        await new Promise((resolve) => setTimeout(resolve, 0))

        expect(button.dataset.copied).toBeDefined()
    })

    it('stays copied while the pointer is on the button and resets after it leaves', async () => {
        vi.useFakeTimers()
        initCopyButtons()
        const button = document.querySelector<HTMLButtonElement>('[data-copy]')!

        button.dispatchEvent(new Event('mouseenter'))
        button.click()
        await vi.advanceTimersByTimeAsync(0)
        await vi.advanceTimersByTimeAsync(10000)

        expect(button.hasAttribute('data-copied')).toBe(true)

        button.dispatchEvent(new Event('mouseleave'))
        await vi.advanceTimersByTimeAsync(2100)

        expect(button.hasAttribute('data-copied')).toBe(false)
        vi.useRealTimers()
    })

    it('leaves the button hidden when the clipboard is unavailable', () => {
        Object.assign(navigator, { clipboard: undefined })
        initCopyButtons()

        expect(
            document.querySelector<HTMLButtonElement>('[data-copy]')!.hidden
        ).toBe(true)
    })

    it('binds once', () => {
        initCopyButtons()
        initCopyButtons()
        document.querySelector<HTMLButtonElement>('[data-copy]')!.click()

        expect(navigator.clipboard.writeText).toHaveBeenCalledTimes(1)
    })
})

describe('initCopyText', () => {
    beforeEach(() => {
        vi.useFakeTimers()
        Object.assign(navigator, {
            clipboard: { writeText: vi.fn(async () => undefined) },
        })
        document.body.innerHTML =
            '<button data-copy-text="npx skills add x">Copy install command</button>'
        initCopyText()
    })

    afterEach(() => vi.useRealTimers())

    it('copies the text, confirms, then restores the label', async () => {
        const button = document.querySelector('button')!
        button.click()
        await Promise.resolve()
        await Promise.resolve()

        expect(navigator.clipboard.writeText).toHaveBeenCalledWith(
            'npx skills add x'
        )
        expect(button.textContent).toBe('Copied!')
        expect(button.hasAttribute('data-copied')).toBe(true)

        vi.advanceTimersByTime(1500)
        expect(button.textContent).toBe('Copy install command')
        expect(button.hasAttribute('data-copied')).toBe(false)
    })
})

describe('initCopyPage', () => {
    let written: string[]

    beforeEach(() => {
        written = []
        Object.assign(navigator, {
            clipboard: {
                writeText: vi.fn(
                    async (text: string) => void written.push(text)
                ),
            },
        })
        vi.stubGlobal(
            'fetch',
            vi.fn(async () => new Response('# Title\n\nBody'))
        )
        document.body.innerHTML = `<div class="page-actions">
            <button hidden type="button" data-copy-page="/page.md"><span class="page-actions__label">Copy page</span></button>
        </div>`
    })

    afterEach(() => {
        vi.unstubAllGlobals()
    })

    it('reveals the button, copies the Markdown and says so', async () => {
        initCopyPage()
        const button =
            document.querySelector<HTMLButtonElement>('[data-copy-page]')!
        const label = button.querySelector('.page-actions__label')!

        expect(button.hidden).toBe(false)
        button.click()
        await vi.waitFor(() => expect(written).toEqual(['# Title\n\nBody']))

        expect(label.textContent).toBe('Copied')
        expect(fetch).toHaveBeenCalledWith('/page.md')
    })

    it('copies nothing when the Markdown cannot be fetched', async () => {
        vi.stubGlobal(
            'fetch',
            vi.fn(async () => new Response('', { status: 404 }))
        )
        initCopyPage()
        document.querySelector<HTMLButtonElement>('[data-copy-page]')!.click()
        await new Promise((resolve) => setTimeout(resolve, 0))

        expect(fetch).toHaveBeenCalled()
        expect(written).toEqual([])
    })
})
