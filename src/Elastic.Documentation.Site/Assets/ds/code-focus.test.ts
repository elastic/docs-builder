import { hiddenRuns, initCodeFocus, parseRanges } from './code-focus'
import { codeText } from './copy'

const lines = (count: number) =>
    Array.from({ length: count }, (_, i) => `line ${i + 1}`).join('\n')

const focused = (focus: string, code: string, after = '') => `
<figure class="code-block" data-language="python" data-focus="${focus}">
    <figcaption>
        <div data-focus-view hidden>
            <button type="button" aria-pressed="true" data-focus-view-option="focused">Focused</button>
            <button type="button" aria-pressed="false" data-focus-view-option="full">Full example</button>
        </div>
        <div data-copy-group>
            <button data-copy="shown" type="button" hidden>Copy</button>
            <button data-copy-menu type="button" aria-expanded="false" hidden></button>
            <div data-copy-menu-list hidden>
                <button data-copy="shown" type="button"><span class="code-block__copy-option-hint"></span></button>
                <button data-copy="full" type="button"><span class="code-block__copy-option-hint"></span></button>
            </div>
        </div>
    </figcaption>
    <pre><code>${code}</code></pre>
</figure>${after}`

describe('parseRanges', () => {
    it('reads ranges and single lines separated by spaces', () => {
        expect(parseRanges('1-3  12-20 7')).toEqual([
            [1, 3],
            [12, 20],
            [7, 7],
        ])
    })
})

describe('hiddenRuns', () => {
    it('returns the lines around and between the focus ranges', () => {
        expect(
            hiddenRuns(
                [
                    [3, 4],
                    [7, 7],
                ],
                9
            )
        ).toEqual([
            [1, 2],
            [5, 6],
            [8, 9],
        ])
    })
})

describe('initCodeFocus', () => {
    beforeEach(() => {
        Object.assign(navigator, { clipboard: { writeText: vi.fn() } })
    })

    it('hides the lines outside the focus behind one row per run', () => {
        document.body.innerHTML = focused('3-4', lines(6))
        initCodeFocus()

        const all = document.querySelectorAll<HTMLElement>('.code-block__line')
        expect(Array.from(all).map((l) => l.hidden)).toEqual([
            true,
            true,
            false,
            false,
            true,
            true,
        ])
        const gaps = document.querySelectorAll('[data-code-gap]')
        expect(Array.from(gaps).map((g) => g.textContent)).toEqual([
            '⋯2 lines hiddenShow',
            '⋯2 lines hiddenShow',
        ])
        expect(all[2].dataset.line).toBe('3')
    })

    it('reveals a run in place and hides it again', () => {
        document.body.innerHTML = focused('3-4', lines(6))
        initCodeFocus()
        const gap =
            document.querySelector<HTMLButtonElement>('[data-code-gap]')!

        gap.click()
        expect(gap.getAttribute('aria-expanded')).toBe('true')
        expect(gap.textContent).toBe('Hide lines 1–2')
        expect(
            document.querySelector<HTMLElement>('.code-block__line')!.hidden
        ).toBe(false)

        gap.click()
        expect(
            document.querySelector<HTMLElement>('.code-block__line')!.hidden
        ).toBe(true)
    })

    it('copies only the lines on screen, or every line', () => {
        document.body.innerHTML = focused('3-4', lines(6))
        initCodeFocus()
        const block = document.querySelector('figure')!

        expect(codeText(block, 'shown')).toBe('line 3\nline 4')
        expect(codeText(block, 'full')).toBe(lines(6))
    })

    it('lets a callout in hidden lines reveal its line', () => {
        document.body.innerHTML = focused(
            '3',
            'one<span class="code-callout" data-index="1"></span>\ntwo\nthree',
            '<ol class="code-callouts"><li>First</li></ol>'
        )
        initCodeFocus()

        expect(
            document.querySelector('[data-code-gap]')!.textContent
        ).toContain('includes')
        const reveal =
            document.querySelector<HTMLButtonElement>('[data-code-reveal]')!
        expect(document.querySelector('li')!.textContent).toBe(
            'First · in hidden lines. Show line 1'
        )
        Element.prototype.scrollIntoView = vi.fn()
        reveal.click()
        expect(
            document.querySelector<HTMLElement>('.code-block__line')!.hidden
        ).toBe(false)
    })

    it('shows a callout reveal button only while its line is hidden', () => {
        document.body.innerHTML = focused(
            '3',
            'one<span class="code-callout" data-index="1"></span>\ntwo<span class="code-callout" data-index="2"></span>\nthree',
            '<ol class="code-callouts"><li>First</li><li>Second</li></ol>'
        )
        initCodeFocus()
        Element.prototype.scrollIntoView = vi.fn()
        const [first, second] = Array.from(
            document.querySelectorAll<HTMLButtonElement>('[data-code-reveal]')
        )
        const notes = () =>
            Array.from(
                document.querySelectorAll<HTMLElement>(
                    '[data-code-reveal-note]'
                )
            ).map((note) => note.hidden)
        const gap =
            document.querySelector<HTMLButtonElement>('[data-code-gap]')!

        first.click()
        expect(notes()).toEqual([true, true])

        gap.click()
        expect(notes()).toEqual([false, false])
        expect(second.isConnected).toBe(true)
    })

    it('shows every line in the full view and keeps the focused view as it was', () => {
        document.body.innerHTML = focused(
            '3-4',
            'one<span class="code-callout" data-index="1"></span>\ntwo\nthree\nfour\nfive\nsix',
            '<ol class="code-callouts"><li>First</li></ol>'
        )
        initCodeFocus()
        const view = document.querySelector<HTMLElement>('[data-focus-view]')!
        const [focusedView, fullView] = Array.from(
            view.querySelectorAll<HTMLButtonElement>('button')
        )
        const gaps = Array.from(
            document.querySelectorAll<HTMLButtonElement>('[data-code-gap]')
        )
        const hiddenLines = () =>
            Array.from(
                document.querySelectorAll<HTMLElement>('.code-block__line')
            ).filter((line) => line.hidden).length
        expect(view.hidden).toBe(false)
        gaps[1].click()

        fullView.click()
        expect(fullView.getAttribute('aria-pressed')).toBe('true')
        expect(focusedView.getAttribute('aria-pressed')).toBe('false')
        expect(hiddenLines()).toBe(0)
        expect(gaps.map((gap) => gap.hidden)).toEqual([true, true])
        expect(
            document.querySelector<HTMLElement>('[data-code-reveal-note]')!
                .hidden
        ).toBe(true)
        expect(document.querySelector('[data-revealed]')).toBeNull()

        focusedView.click()
        expect(hiddenLines()).toBe(2)
        expect(gaps.map((gap) => gap.hidden)).toEqual([false, false])
        expect(gaps[1].getAttribute('aria-expanded')).toBe('true')
    })

    it('numbers console requests and bodies as one sequence', () => {
        document.body.innerHTML = focused('1', '')
        document.querySelector('pre')!.innerHTML =
            '<code class="language-apiheader">GET /_search</code>\n<code class="language-json">{\n  "size": 0\n}</code>'
        initCodeFocus()

        const all = document.querySelectorAll<HTMLElement>('.code-block__line')
        expect(Array.from(all).map((l) => l.dataset.line)).toEqual([
            '1',
            '2',
            '3',
            '4',
        ])
        expect(codeText(document.querySelector('figure')!, 'shown')).toBe(
            'GET /_search'
        )
        expect(codeText(document.querySelector('figure')!, 'full')).toBe(
            'GET /_search\n{\n  "size": 0\n}'
        )
    })

    it('opens the copy menu and fills in the line counts', () => {
        document.body.innerHTML = focused('3-4', lines(6))
        initCodeFocus()
        const toggle =
            document.querySelector<HTMLButtonElement>('[data-copy-menu]')!

        expect(toggle.hidden).toBe(false)
        toggle.click()
        expect(
            document.querySelector<HTMLElement>('[data-copy-menu-list]')!.hidden
        ).toBe(false)
        expect(
            Array.from(
                document.querySelectorAll('.code-block__copy-option-hint')
            ).map((h) => h.textContent)
        ).toEqual(['2 of 6 lines, as on screen', 'All 6 lines, ready to run'])
    })
})
