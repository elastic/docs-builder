// Below 1100px the rail has no room beside the article, so the page actions leave it and sit right after the page title.
// Wider, they return to the top of the rail. The query is the one layout.css uses for the same switch.
const NARROW = '(max-width: 1100px)'

let listening = false

export function placePageActions(scope: ParentNode = document) {
    const root =
        scope instanceof Document ? scope : (scope.ownerDocument ?? document)
    const actions = root.querySelector<HTMLElement>('.page-actions')
    const rail = root.querySelector<HTMLElement>('.layout__rail')
    const title = root.querySelector<HTMLElement>('#markdown-content h1')
    if (!actions || !rail) return
    if (window.matchMedia(NARROW).matches && title) {
        if (title.nextElementSibling !== actions) title.after(actions)
    } else if (actions.parentElement !== rail) {
        rail.prepend(actions)
    }
    if (listening) return
    listening = true
    window
        .matchMedia(NARROW)
        .addEventListener('change', () => placePageActions(document))
}
