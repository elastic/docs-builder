import { changesApiTree } from '../api-navigation'
import { refreshNav } from './nav'

// A boosted link swaps #main-container, which holds the content, the rail and the sidebar. Moving between pages of the same
// section should only replace the content and the rail beside it: the sidebar keeps its folders, scroll position and
// large lazily-filled tree, and nothing the reader is pointing at is rebuilt. These are the cases, decided from the
// response text:
//   same layout, same sidebar   swap only the main area (#layout-main, or #api-content-grid on API pages)
//   anything else               the whole #main-container, as htmx would
const mainIds = ['api-content-grid', 'layout-main']

export type SwapPlan = { kind: 'main'; id: string } | { kind: 'full' }

const full: SwapPlan = { kind: 'full' }

// Which sidebar a page shows: its heading and the content hash of its tree. Pages of one section share both.
export function navSurfaceKey(root: ParentNode): string {
    const side = root.querySelector('[data-nav-side]')
    if (!side) return ''
    const heading = side.getAttribute('data-nav-heading') ?? ''
    const tree = side.querySelector('.nav-tree')?.id ?? ''
    return `${tree}::${heading}`
}

// The layout modifier classes of the page: layout--three, layout--bands layout--wash, ...
export function layoutKind(root: ParentNode): string {
    for (const element of root.querySelectorAll('[class]'))
        if (element.classList.contains('layout'))
            return [...element.classList]
                .filter((name) => name.startsWith('layout--'))
                .sort()
                .join(' ')
    return ''
}

export function planSwap(
    current: Document,
    responseHtml: string,
    requestPath: string,
    currentPath: string
): SwapPlan {
    const next = new DOMParser().parseFromString(responseHtml, 'text/html')
    const id = mainIds.find(
        (candidate) =>
            current.getElementById(candidate) && next.getElementById(candidate)
    )
    if (!id) return full
    if (id === 'api-content-grid' && changesApiTree(requestPath, currentPath))
        return full
    if (layoutKind(current) !== layoutKind(next)) return full
    // No sidebar on either side is the same surface too, but nothing is kept by a partial swap then.
    const surface = navSurfaceKey(current)
    if (surface === '' || surface !== navSurfaceKey(next)) return full
    return { kind: 'main', id }
}

type BeforeSwapDetail = {
    target?: EventTarget
    selectOverride?: string
    serverResponse?: string
    xhr?: { response?: string }
    shouldSwap?: boolean
    boosted?: boolean
    pathInfo?: { requestPath?: string; anchor?: string }
}

function responseText(detail: BeforeSwapDetail): string {
    if (typeof detail.serverResponse === 'string') return detail.serverResponse
    return typeof detail.xhr?.response === 'string' ? detail.xhr.response : ''
}

let retargeted = false
let scrollToTop = false
let incomingHead: Element | null = null

// The head of the rail is the page's own: its version chip and menu come from the page's versioning, which differs between pages of
// one section. The sidebar stays, so the row and the menu are replaced by the response's; the find field and the levels stay.
export function syncRailHead(live: ParentNode, incoming: ParentNode | null) {
    if (!incoming) return
    const keep = live.querySelector('.rail-head__current')
    const fresh = incoming.querySelector('.rail-head__current')
    if (keep && fresh) keep.replaceWith(fresh.cloneNode(true))
    const menu = live.querySelector('.rail-head__menu')
    const freshMenu = incoming.querySelector('.rail-head__menu')
    if (menu && freshMenu) menu.replaceWith(freshMenu.cloneNode(true))
    else if (menu) menu.remove()
    else if (freshMenu)
        live.querySelector('.rail-head__current')?.after(
            freshMenu.cloneNode(true)
        )
}

function onBeforeSwap(event: Event) {
    retargeted = false
    scrollToTop = false
    const detail = (event as CustomEvent<BeforeSwapDetail>).detail
    if (!detail || detail.shouldSwap === false) return
    // Only the page navigation: a widget that swaps something else keeps its own target.
    if (!(detail.target instanceof HTMLElement)) return
    if (detail.target.id !== 'main-container') return
    const html = responseText(detail)
    if (!html) return
    // hx-swap="show:none" keeps htmx from scrolling, so a new page starts at the top here, unless the link points at an anchor.
    scrollToTop = !detail.pathInfo?.anchor

    const plan = planSwap(
        document,
        html,
        detail.pathInfo?.requestPath ?? '',
        window.location.pathname
    )
    if (plan.kind !== 'main') return
    const target = document.getElementById(plan.id)
    if (!target) return
    detail.target = target
    detail.selectOverride = `#${plan.id}`
    retargeted = true
    incomingHead = new DOMParser()
        .parseFromString(html, 'text/html')
        .querySelector('#pages-nav .rail-head')
}

// The sidebar stayed, so its current mark moves here. The drawer a phone opened from the rail closes on navigation, as it
// did when the whole layout was replaced.
function onAfterSettle() {
    if (scrollToTop) {
        scrollToTop = false
        window.scrollTo(0, 0)
    }
    if (!retargeted) return
    retargeted = false
    const head = document.querySelector('#pages-nav .rail-head')
    if (head) syncRailHead(head, incomingHead)
    incomingHead = null
    document
        .querySelectorAll<HTMLElement>('#pages-nav [data-nav-side]')
        .forEach(refreshNav)
    const toggle = document.getElementById('pages-nav-hamburger')
    if (toggle instanceof HTMLInputElement) toggle.checked = false
}

export function initNavSwap() {
    document.addEventListener('htmx:beforeSwap', onBeforeSwap)
    document.addEventListener('htmx:afterSettle', onAfterSettle)
}
