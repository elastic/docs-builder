// One raised pill glides under the current tab of a tab set, as it does under the docs bar's current tab. The pill is the set's ::before,
// placed by these custom properties, so the tabs keep their markup. The first placement does not animate; moves after it do (see the tab
// CSS). Without this script the current tab keeps its own raised look.
const placed = new WeakSet<HTMLElement>()

function currentTab(set: HTMLElement): HTMLElement | null {
    const input = set.querySelector<HTMLInputElement>(
        ':scope > .tab-set__input:checked'
    )
    const label = input?.nextElementSibling
    return label instanceof HTMLElement ? label : null
}

export function placeTabGlide(set: HTMLElement) {
    const tab = currentTab(set)
    // A set inside a closed dropdown or another tab has no size; the observer places it when it appears.
    if (!tab || tab.offsetWidth === 0) {
        delete set.dataset.glide
        placed.delete(set)
        return
    }
    set.style.setProperty('--glide-x', `${tab.offsetLeft}px`)
    set.style.setProperty('--glide-y', `${tab.offsetTop}px`)
    set.style.setProperty('--glide-w', `${tab.offsetWidth}px`)
    set.style.setProperty('--glide-h', `${tab.offsetHeight}px`)
    if (placed.has(set)) return
    placed.add(set)
    set.dataset.glide = 'placing'
    requestAnimationFrame(() => (set.dataset.glide = 'ready'))
}

let listening = false

export function initTabGlides(scope: ParentNode = document) {
    const observer =
        typeof ResizeObserver === 'undefined'
            ? undefined
            : new ResizeObserver((entries) =>
                  entries.forEach((e) => placeTabGlide(e.target as HTMLElement))
              )
    scope
        .querySelectorAll<HTMLElement>('.tab-set:not([data-glide-bound])')
        .forEach((set) => {
            set.dataset.glideBound = ''
            placeTabGlide(set)
            observer?.observe(set)
        })
    if (listening) return
    listening = true
    // A radio's change covers a click, the arrow keys and a synced selection, which other sets follow in the same event.
    document.addEventListener('change', (event) => {
        if (!(event.target as Element).matches?.('.tab-set__input')) return
        document
            .querySelectorAll<HTMLElement>('.tab-set[data-glide-bound]')
            .forEach(placeTabGlide)
    })
    void document.fonts?.ready.then(() =>
        document
            .querySelectorAll<HTMLElement>('.tab-set[data-glide-bound]')
            .forEach(placeTabGlide)
    )
}
