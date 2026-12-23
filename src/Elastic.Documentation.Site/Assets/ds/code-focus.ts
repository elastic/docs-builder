// Collapses the lines of a code block outside its focus ranges ([data-focus="14-20"]) behind a row that expands them.
// Without JavaScript the whole block shows. Hidden lines stay in the DOM with the hidden attribute, so the full example
// can still be copied. The gutter keeps the source numbering, so a jump in the numbers shows where lines are hidden.
import { splitLines } from './code-lines'

type Range = [from: number, to: number]

export function parseRanges(spec: string): Range[] {
    return spec
        .split(/\s+/)
        .filter(Boolean)
        .map((token) => {
            const [from, to = from] = token.split('-').map(Number)
            return [from, to] as Range
        })
        .filter(([from, to]) => from >= 1 && to >= from)
}

// The runs of consecutive lines that no focus range covers.
export function hiddenRuns(focus: Range[], total: number): Range[] {
    const shown = new Set<number>()
    focus.forEach(([from, to]) => {
        for (let n = from; n <= Math.min(to, total); n++) shown.add(n)
    })
    const runs: Range[] = []
    for (let n = 1; n <= total; n++) {
        if (shown.has(n)) continue
        const last = runs[runs.length - 1]
        if (last && last[1] === n - 1) last[1] = n
        else runs.push([n, n])
    }
    return runs
}

// Console blocks hold one code element per request line and per body; each is split on its own and numbered as one sequence.
function lineElements(pre: HTMLElement): HTMLElement[] {
    pre.querySelectorAll<HTMLElement>('code:not([data-lines])').forEach(
        (code) => {
            const lines = splitLines(code.innerHTML)
            code.innerHTML = lines.join('')
            code.dataset.lines = String(lines.length)
        }
    )
    // The newlines between code elements would add blank rows now that each line is a block.
    Array.from(pre.childNodes)
        .filter((node) => node.nodeType === Node.TEXT_NODE)
        .forEach((node) => node.remove())
    return Array.from(pre.querySelectorAll<HTMLElement>('.code-block__line'))
}

function gapLabel(from: number, to: number, expanded: boolean): string {
    const count = to - from + 1
    if (expanded)
        return from === to ? `Hide line ${from}` : `Hide lines ${from}–${to}`
    return count === 1 ? '1 line hidden' : `${count} lines hidden`
}

const ICON_SHOW =
    '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m7 15 5 5 5-5"></path><path d="m7 9 5-5 5 5"></path></svg>'
const ICON_HIDE =
    '<svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m7 20 5-5 5 5"></path><path d="m7 4 5 5 5-5"></path></svg>'

function renderGap(gap: HTMLButtonElement, run: Range, callouts: string[]) {
    const expanded = gap.getAttribute('aria-expanded') === 'true'
    const includes =
        !expanded && callouts.length > 0
            ? `<span class="code-block__gap-includes">includes ${callouts
                  .map(
                      (i) =>
                          `<span class="code-callout" data-index="${i}"></span>`
                  )
                  .join('')}</span>`
            : ''
    gap.innerHTML =
        `<span class="code-block__gap-marker" aria-hidden="true">${expanded ? ICON_HIDE : '⋯'}</span>` +
        `<span class="code-block__gap-label">${gapLabel(run[0], run[1], expanded)}</span>` +
        includes +
        (expanded
            ? ''
            : `<span class="code-block__gap-action" aria-hidden="true">Show${ICON_SHOW}</span>`)
}

function updateCounts(block: HTMLElement, lines: HTMLElement[]) {
    const shown = lines.filter((line) => !line.hidden).length
    block
        .querySelectorAll<HTMLElement>(
            '[data-copy="shown"] .code-block__copy-option-hint'
        )
        .forEach(
            (hint) =>
                (hint.textContent = `${shown} of ${lines.length} lines, as on screen`)
        )
    block
        .querySelectorAll<HTMLElement>(
            '[data-copy="full"] .code-block__copy-option-hint'
        )
        .forEach(
            (hint) =>
                (hint.textContent = `All ${lines.length} lines, ready to run`)
        )
}

// Fired on the block when lines show or hide, so callout reveal buttons follow their line.
const FOCUS_CHANGE = 'code-focus:change'

// In the full view every line shows and the rows step aside; each run keeps its own open state for the focused view.
const isFull = (block: HTMLElement) => block.dataset.focusView === 'full'

function applyRun(
    block: HTMLElement,
    lines: HTMLElement[],
    run: Range,
    gap: HTMLButtonElement
) {
    const full = isFull(block)
    const expanded = gap.getAttribute('aria-expanded') === 'true'
    gap.hidden = full
    for (let n = run[0]; n <= run[1]; n++) {
        const line = lines[n - 1]
        line.hidden = !full && !expanded
        if (!full && expanded) line.dataset.revealed = ''
        else delete line.dataset.revealed
    }
}

function initGaps(block: HTMLElement, lines: HTMLElement[], runs: Range[]) {
    const reveals: Array<(n: number) => void> = []
    const applies: Array<() => void> = []
    const refresh = () => {
        applies.forEach((apply) => apply())
        updateCounts(block, lines)
        block.dispatchEvent(new Event(FOCUS_CHANGE))
    }
    runs.forEach((run) => {
        const callouts = lines
            .slice(run[0] - 1, run[1])
            .flatMap((line) =>
                Array.from(
                    line.querySelectorAll<HTMLElement>('.code-callout')
                ).map((c) => c.dataset.index ?? '')
            )
        const gap = document.createElement('button')
        gap.type = 'button'
        gap.className = 'code-block__gap'
        gap.dataset.codeGap = ''
        gap.setAttribute('aria-expanded', 'false')
        renderGap(gap, run, callouts)
        lines[run[0] - 1].before(gap)
        applies.push(() => applyRun(block, lines, run, gap))

        const toggle = (expand: boolean) => {
            gap.setAttribute('aria-expanded', String(expand))
            renderGap(gap, run, callouts)
            refresh()
        }
        gap.addEventListener('click', () =>
            toggle(gap.getAttribute('aria-expanded') !== 'true')
        )
        reveals.push((n) => {
            if (n >= run[0] && n <= run[1]) toggle(true)
        })
    })
    refresh()
    return {
        reveal: (n: number) => reveals.forEach((reveal) => reveal(n)),
        refresh,
    }
}

function initViewToggle(block: HTMLElement, refresh: () => void) {
    const group = block.querySelector<HTMLElement>('[data-focus-view]')
    if (!group) return
    const options = Array.from(
        group.querySelectorAll<HTMLButtonElement>('[data-focus-view-option]')
    )
    group.hidden = false
    options.forEach((option) =>
        option.addEventListener('click', () => {
            block.dataset.focusView = option.dataset.focusViewOption
            options.forEach((o) =>
                o.setAttribute('aria-pressed', String(o === option))
            )
            refresh()
        })
    )
}

// A callout whose line is hidden keeps its place in the list, with a note and a button that reveals the line.
function initCalloutReveals(
    block: HTMLElement,
    lines: HTMLElement[],
    reveal: (n: number) => void
) {
    const list = block.nextElementSibling
    if (!list?.matches('ol.code-callouts')) return
    const items = Array.from(list.children) as HTMLElement[]
    lines.forEach((line, i) => {
        line.querySelectorAll<HTMLElement>('.code-callout').forEach(
            (callout) => {
                const item = items[Number(callout.dataset.index) - 1]
                if (
                    !item ||
                    !line.hidden ||
                    item.querySelector('[data-code-reveal]')
                )
                    return
                const button = document.createElement('button')
                button.type = 'button'
                button.className = 'code-block__reveal'
                button.dataset.codeReveal = ''
                button.textContent = `Show line ${i + 1}`
                const note = document.createElement('span')
                note.className = 'code-block__reveal-note'
                note.dataset.codeRevealNote = ''
                note.append(' · in hidden lines. ', button)
                block.addEventListener(FOCUS_CHANGE, () => {
                    note.hidden = !line.hidden
                })
                button.addEventListener('click', () => {
                    reveal(i + 1)
                    line.scrollIntoView({
                        block: 'nearest',
                        behavior: 'smooth',
                    })
                })
                item.append(note)
            }
        )
    })
}

function initCopyMenu(block: HTMLElement) {
    const toggle = block.querySelector<HTMLButtonElement>('[data-copy-menu]')
    const menu = block.querySelector<HTMLElement>('[data-copy-menu-list]')
    const primary = block.querySelector<HTMLButtonElement>(
        '[data-copy-group] > [data-copy]'
    )
    if (!toggle || !menu || !navigator.clipboard) return

    const setOpen = (open: boolean) => {
        menu.hidden = !open
        toggle.setAttribute('aria-expanded', String(open))
    }
    toggle.hidden = false
    toggle.addEventListener('click', () => setOpen(menu.hidden))
    menu.querySelectorAll<HTMLButtonElement>('[data-copy]').forEach((option) =>
        option.addEventListener('click', () => {
            setOpen(false)
            if (!primary) return
            primary.dataset.copied = ''
            window.setTimeout(() => delete primary.dataset.copied, 2000)
            primary.focus()
        })
    )
    block.addEventListener('keydown', (event) => {
        if (event.key !== 'Escape' || menu.hidden) return
        setOpen(false)
        toggle.focus()
    })
    document.addEventListener('click', (event) => {
        if (
            !menu.hidden &&
            !block
                .querySelector('[data-copy-group]')
                ?.contains(event.target as Node)
        )
            setOpen(false)
    })
}

export function initCodeFocus(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLElement>(
            '.code-block[data-focus]:not([data-focus-bound])'
        )
        .forEach((block) => {
            const pre = block.querySelector<HTMLElement>('pre')
            if (!pre) return
            block.dataset.focusBound = ''
            block.dataset.numbered = ''
            const lines = lineElements(pre)
            lines.forEach((line, i) => (line.dataset.line = String(i + 1)))
            const runs = hiddenRuns(
                parseRanges(block.dataset.focus ?? ''),
                lines.length
            )
            const { reveal, refresh } = initGaps(block, lines, runs)
            initCalloutReveals(block, lines, reveal)
            initViewToggle(block, refresh)
            initCopyMenu(block)
        })
}
