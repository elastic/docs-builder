// Filters the docsets on the Codex home as you type and by group. The list is complete without it, so the bar is rendered hidden
// and revealed here. Hooks are data attributes: [data-codex-sections] holds the bar, the group sections and the cards.
export function cardMatches(text: string, query: string): boolean {
    return text.toLowerCase().includes(query.trim().toLowerCase())
}

type FilterState = { query: string; group: string }

function applyFilter(root: HTMLElement, { query, group }: FilterState) {
    let visibleCards = 0
    root.querySelectorAll<HTMLElement>('[data-codex-section]').forEach(
        (section) => {
            const inGroup =
                group === 'all' || section.dataset.codexSection === group
            let visibleInSection = 0
            section
                .querySelectorAll<HTMLElement>('[data-codex-card]')
                .forEach((card) => {
                    const hit =
                        inGroup && cardMatches(card.textContent ?? '', query)
                    card.hidden = !hit
                    if (hit) visibleInSection++
                })
            section.hidden = visibleInSection === 0
            const count =
                section.querySelector<HTMLElement>('[data-codex-count]')
            if (count) count.textContent = String(visibleInSection)
            visibleCards += visibleInSection
        }
    )
    const empty = root.querySelector<HTMLElement>('[data-codex-empty]')
    if (empty) empty.hidden = visibleCards > 0
}

export function initCodexFilter(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLElement>(
            '[data-codex-filter]:not([data-codex-filter-bound])'
        )
        .forEach((bar) => {
            const root = bar.closest<HTMLElement>('[data-codex-sections]')
            const input = bar.querySelector<HTMLInputElement>(
                '[data-codex-filter-input]'
            )
            if (!root || !input) return
            bar.dataset.codexFilterBound = ''
            bar.hidden = false

            const buttons = Array.from(
                bar.querySelectorAll<HTMLButtonElement>(
                    '[data-codex-filter-group]'
                )
            )
            const state: FilterState = { query: '', group: 'all' }
            const run = () => applyFilter(root, state)

            input.addEventListener('input', () => {
                state.query = input.value
                run()
            })
            buttons.forEach((button) =>
                button.addEventListener('click', () => {
                    state.group = button.dataset.codexFilterGroup ?? 'all'
                    buttons.forEach((other) =>
                        other.setAttribute(
                            'aria-pressed',
                            String(other === button)
                        )
                    )
                    run()
                })
            )
        })
}
