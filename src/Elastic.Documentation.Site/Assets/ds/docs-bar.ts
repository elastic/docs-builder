import { initPreferences } from './preferences'

// htmx swaps #main-container and the docs bar sits above it, so after a boosted navigation the bar would keep the previous page's
// current tab. The response is a whole page, so the bar is taken from it.
export function syncDocsBar(html: string): boolean {
    const current = document.getElementById('docs-bar')
    if (!current) return false
    const next = new DOMParser()
        .parseFromString(html, 'text/html')
        .getElementById('docs-bar')
    // A partial response, such as a search result, has no bar and leaves ours alone.
    if (!next) return false
    current.replaceWith(next)
    // The htmx:load initializers only scan the swapped container, so the new bar's theme switch is bound here. Its menus are popovers
    // that need no binding.
    initPreferences(next)
    placeDocsBar()
    initDocsBarTitle()
    initDocsBarScrolled()
    return true
}

export function initDocsBarSync() {
    // After the swap, so htmx has finished with the DOM it is working on; the response text is still on the request.
    document.addEventListener('htmx:afterSwap', (event) => {
        const xhr = (event as CustomEvent<{ xhr?: XMLHttpRequest }>).detail?.xhr
        if (xhr && typeof xhr.responseText === 'string')
            syncDocsBar(xhr.responseText)
    })
}

// On a phone the docs bar is one row: the menu button and where you are. Its section tabs and actions move into the sidebar sheet,
// which is the one menu for the docs, and the page title takes the "Docs" label's place once it has scrolled out of view.
// Wider, everything goes back into the bar.
const NARROW = '(max-width: 860px)'

let listening = false

// The pill at the bar's right end repeats the current tab, icon and name.
function fillSection(bar: HTMLElement) {
    const pill = bar.querySelector<HTMLElement>('.docs-bar__section')
    const current = document.querySelector<HTMLElement>(
        '.docs-bar__link[aria-current="page"]'
    )
    if (!pill) return
    pill.replaceChildren()
    if (!current) return
    current
        .querySelectorAll<SVGElement>(':scope > svg')
        .forEach((icon) => pill.append(icon.cloneNode(true)))
    const name = current.querySelector('span')?.textContent?.trim()
    if (name) pill.append(name)
}

// The sheet the bar opens: the sidebar when the page has one, otherwise a small sheet of the bar's own. Either holds the tabs and actions.
function layoutSheet(): { sheet: HTMLElement; toggleId: string } | null {
    const sheet = document.getElementById('pages-nav')
    const hasToggle = document.querySelector(
        '.layout:not(.layout--bands) > .layout__drawer-toggle'
    )
    return sheet && hasToggle
        ? { sheet, toggleId: 'pages-nav-hamburger' }
        : null
}

function ownSheet(bar: HTMLElement): { sheet: HTMLElement; toggleId: string } {
    let sheet = document.getElementById('docs-bar-sheet')
    if (!sheet) {
        const toggle = document.createElement('input')
        toggle.type = 'checkbox'
        toggle.className = 'docs-bar__sheet-toggle'
        toggle.id = 'docs-bar-sheet-toggle'
        const scrim = document.createElement('label')
        scrim.className = 'docs-bar__sheet-scrim'
        scrim.htmlFor = toggle.id
        scrim.setAttribute('aria-hidden', 'true')
        sheet = document.createElement('div')
        sheet.id = 'docs-bar-sheet'
        sheet.className = 'docs-bar__sheet'
        bar.after(toggle, scrim, sheet)
    }
    return { sheet, toggleId: 'docs-bar-sheet-toggle' }
}

export function placeDocsBar() {
    const bar = document.querySelector<HTMLElement>('.docs-bar')
    const inner = bar?.querySelector<HTMLElement>('.docs-bar__inner')
    // A swapped-in bar brings its own list and actions; the ones an earlier bar left in a sheet are stale.
    const own = (selector: string) =>
        bar?.querySelector<HTMLElement>(selector) ??
        document.querySelector<HTMLElement>(selector)
    const list = own('.docs-bar__list')
    const actions = own('.docs-bar__actions')
    if (!bar || !inner || !list) return
    document
        .querySelectorAll<HTMLElement>('.docs-bar__list, .docs-bar__actions')
        .forEach((part) => {
            if (part !== list && part !== actions) part.remove()
        })
    if (window.matchMedia(NARROW).matches) {
        const layout = layoutSheet()
        const { sheet, toggleId } = layout ?? ownSheet(bar)
        bar.dataset.sheet = layout ? 'layout' : 'own'
        bar.querySelectorAll<HTMLLabelElement>(
            '.docs-bar__toggle, .docs-bar__section'
        ).forEach((label) => (label.htmlFor = toggleId))
        if (list.parentElement !== sheet) sheet.prepend(list)
        if (actions && actions.parentElement !== sheet) sheet.append(actions)
    } else {
        delete bar.dataset.sheet
        if (list.parentElement !== inner) inner.append(list)
        if (actions && actions.parentElement !== inner) inner.append(actions)
    }
    if (listening) return
    listening = true
    window.matchMedia(NARROW).addEventListener('change', placeDocsBar)
}

let observer: IntersectionObserver | undefined

// Sets data-past-title on the bar while the page's h1 is above the top of the viewport, and copies its text into the bar.
export function initDocsBarTitle() {
    observer?.disconnect()
    const bar = document.querySelector<HTMLElement>('.docs-bar')
    if (bar) fillSection(bar)
    const page = bar?.querySelector<HTMLElement>('.docs-bar__page')
    const title = document.querySelector<HTMLElement>(
        '#markdown-content h1, main h1'
    )
    if (!bar || !page || !title || !('IntersectionObserver' in window)) return
    page.textContent = title.textContent?.trim() ?? ''
    observer = new IntersectionObserver(([entry]) => {
        const above = !entry.isIntersecting && entry.boundingClientRect.top < 0
        if (above) bar.dataset.pastTitle = ''
        else delete bar.dataset.pastTitle
    })
    observer.observe(title)
}

let mastheadObserver: IntersectionObserver | undefined

// Sets data-scrolled on the bar once the masthead above it is out of view, which is when the bar shows the site's mark.
export function initDocsBarScrolled() {
    mastheadObserver?.disconnect()
    const bar = document.querySelector<HTMLElement>('.docs-bar')
    const masthead = document.getElementById('elastic-nav-wrapper')
    if (!bar || !masthead || !('IntersectionObserver' in window)) return
    mastheadObserver = new IntersectionObserver(([entry]) => {
        if (entry.isIntersecting) delete bar.dataset.scrolled
        else bar.dataset.scrolled = ''
    })
    mastheadObserver.observe(masthead)
}
