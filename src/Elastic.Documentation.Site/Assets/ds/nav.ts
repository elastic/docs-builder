import htmx from 'htmx.org'

// Marks the current page in the sidebar, opens its ancestor folders and remembers which folders the reader opened.
// The tree is rendered once per section and shared by every page in it, so "current" can only be decided in the browser.
// Hooks are data attributes and ARIA, never styling classes.
const storagePrefix = 'nav-open:'

function normalize(path: string): string {
    return path.length > 1 ? path.replace(/\/+$/, '') : path
}

function currentPath(): string {
    const fromMeta = document
        .querySelector('meta[name="docs:nav-active"]')
        ?.getAttribute('content')
    return normalize(fromMeta || window.location.pathname)
}

function readOpen(id: string): boolean | null {
    try {
        const stored = window.sessionStorage.getItem(storagePrefix + id)
        return stored === null ? null : stored === '1'
    } catch {
        return null
    }
}

function writeOpen(id: string, open: boolean) {
    try {
        window.sessionStorage.setItem(storagePrefix + id, open ? '1' : '0')
    } catch {
        // storage unavailable: the folder still opens for this page view
    }
}

function toggleOf(group: Element): HTMLInputElement | null {
    return group.querySelector<HTMLInputElement>(':scope > [data-nav-toggle]')
}

function openAncestors(link: Element, tree: Element) {
    for (
        let node = link.parentElement;
        node && node !== tree;
        node = node.parentElement
    ) {
        if (node.classList.contains('nav-tree__group')) {
            const toggle = toggleOf(node)
            if (toggle) toggle.checked = true
        }
    }
}

// A very large tree is published once, as a file, and a page carries only the folders that hold it. The file is kept
// for the rest of the visit, so moving through the section fills the tree in the same frame the page arrives.
const publishedTrees = new Map<string, string>()

function restoreOpenFolders(side: HTMLElement) {
    side.querySelectorAll<HTMLInputElement>('[data-nav-toggle]').forEach(
        (toggle) => {
            const stored = readOpen(toggle.id)
            if (stored !== null) toggle.checked = stored
            toggle.addEventListener('change', () =>
                writeOpen(toggle.id, toggle.checked)
            )
        }
    )
}

function fillTree(tree: HTMLElement, rows: string) {
    tree.innerHTML = rows
    delete tree.dataset.navSrc
    // The rows arrive after htmx has scanned the page, so its links are not boosted until it is told about them; without
    // this a click is a full page load, which reloads the global nav as well.
    htmx.process(tree)
}

async function fetchTree(
    side: HTMLElement,
    tree: HTMLElement,
    src: string,
    saved: number | null
) {
    try {
        const response = await fetch(src)
        // The core of the page stays as it is when the file is not there.
        if (!response.ok) return
        const rows = await response.text()
        publishedTrees.set(src, rows)
        if (!tree.isConnected) return
        fillTree(tree, rows)
        restoreOpenFolders(side)
        markCurrent(side)
        drawGutter(side)
        settleScroll(side, saved)
    } catch {
        // offline: the folders that hold the current page are already there
    }
}

export function initNav(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLElement>('[data-nav-side]:not([data-nav-bound])')
        .forEach((side) => {
            side.dataset.navBound = ''
            const saved = readScroll(side)

            const tree = side.querySelector<HTMLElement>(
                '.nav-tree[data-nav-src]'
            )
            const src = tree?.dataset.navSrc
            const published =
                src === undefined ? undefined : publishedTrees.get(src)
            if (tree && published !== undefined) fillTree(tree, published)

            // Restore what the reader opened or closed, then make sure the current page is visible.
            restoreOpenFolders(side)
            markCurrent(side)
            bindGutter(side)

            if (tree && src !== undefined && published === undefined)
                void fetchTree(side, tree, src, saved)
            else settleScroll(side, saved)
        })
}

// The gutter path: a lane left of the tree that runs from the top-level ancestor of the current page down to it, one dot
// per ancestor. When an ancestor is folded the path stops at it, so the dot says where the current page is hidden.
// A top-level current page has no path. Dots are mouse shortcuts to the ancestors; the links in the tree are what
// keyboards and screen readers use, so the lane is hidden from both.
export type GutterStop = {
    link: HTMLAnchorElement
    kind: 'ancestor' | 'folded' | 'current'
}

export function gutterPath(tree: Element): GutterStop[] {
    const current = tree.querySelector<HTMLAnchorElement>(
        'a.nav-tree__link[aria-current="page"]'
    )
    if (!current) return []

    const ancestors: HTMLAnchorElement[] = []
    const folded = new Set<HTMLAnchorElement>()
    for (
        let node = current.parentElement;
        node && node !== tree;
        node = node.parentElement
    ) {
        if (!node.classList.contains('nav-tree__group')) continue
        const link = node.querySelector<HTMLAnchorElement>(
            ':scope > .nav-tree__row > a.nav-tree__link'
        )
        if (!link || link === current) continue
        ancestors.unshift(link)
        if (toggleOf(node)?.checked === false) folded.add(link)
    }
    if (ancestors.length === 0) return []

    const stops: GutterStop[] = []
    for (const link of ancestors) {
        if (folded.has(link)) return [...stops, { link, kind: 'folded' }]
        stops.push({ link, kind: 'ancestor' })
    }
    return [...stops, { link: current, kind: 'current' }]
}

const laneHeight = 34

export function drawGutter(side: Element) {
    const scroller = side.querySelector<HTMLElement>('.nav-side__scroll')
    const tree = side.querySelector('.nav-tree')
    if (!scroller || !tree) return

    scroller.querySelector(':scope > .nav-gutter')?.remove()
    const stops = gutterPath(tree)
    if (stops.length === 0) return

    const origin = scroller.getBoundingClientRect().top - scroller.scrollTop
    const rows = stops.map(({ link }) => {
        const box = link.getBoundingClientRect()
        return box.top - origin + Math.min(box.height, laneHeight) / 2
    })

    const lane = document.createElement('div')
    lane.className = 'nav-gutter'
    lane.setAttribute('aria-hidden', 'true')
    if (stops.length > 1) {
        const line = document.createElement('span')
        line.className = 'nav-gutter__line'
        line.style.top = `${rows[0]}px`
        line.style.height = `${rows[rows.length - 1] - rows[0]}px`
        lane.append(line)
    }
    stops.forEach(({ link, kind }, i) => {
        const dot = document.createElement('a')
        dot.className = `nav-gutter__dot nav-gutter__dot--${kind}`
        dot.setAttribute('href', link.getAttribute('href') ?? '')
        dot.tabIndex = -1
        dot.style.top = `${rows[i]}px`
        dot.title = link.textContent?.trim() ?? ''
        lane.append(dot)
    })
    scroller.append(lane)
}

function bindGutter(side: HTMLElement) {
    const draw = () => drawGutter(side)
    // A folder opens with its own animation: draw once the rows have moved, then again as it settles.
    side.addEventListener('change', (event) => {
        if (!(event.target instanceof HTMLInputElement)) return
        if (!event.target.matches('[data-nav-toggle]')) return
        requestAnimationFrame(draw)
        window.setTimeout(draw, 260)
    })
    const tree = side.querySelector('.nav-tree')
    if (tree && typeof ResizeObserver !== 'undefined')
        new ResizeObserver(draw).observe(tree)
    draw()
}

export function markCurrent(side: ParentNode = document) {
    const path = currentPath()
    const tree = side.querySelector('.nav-tree')
    if (!tree) return

    const link = Array.from(
        tree.querySelectorAll<HTMLAnchorElement>('a.nav-tree__link')
    ).find(
        (a) =>
            normalize(new URL(a.href, window.location.href).pathname) === path
    )
    // The section's title is the link to its index. It sits in the rail head, above the tree, in the same sidebar.
    const head =
        (side instanceof Element ? side.closest('#pages-nav') : null) ?? side
    const title = head.querySelector<HTMLAnchorElement>('a[data-rail-title]')
    const titleIsCurrent =
        !link &&
        title !== null &&
        normalize(new URL(title.href, window.location.href).pathname) === path
    // A page shown under another address, such as a preview, keeps the mark the server put on its own link.
    if (!link && !titleIsCurrent) return

    head.querySelectorAll('[aria-current="page"]').forEach((current) =>
        current.removeAttribute('aria-current')
    )
    if (!link) {
        title?.setAttribute('aria-current', 'page')
        return
    }
    link.setAttribute('aria-current', 'page')
    openAncestors(link, tree)

    const scroller = link.closest<HTMLElement>('.nav-side__scroll')
    if (scroller) centerInScroller(link, scroller)
}

// After a swap that left the sidebar in place: move the current mark to the new page without moving the tree under the
// reader's pointer. The tree only scrolls when the new current page is out of view.
export function refreshNav(side: HTMLElement) {
    const scroller = side.querySelector<HTMLElement>('.nav-side__scroll')
    const before = scroller?.scrollTop ?? 0
    markCurrent(side)
    if (scroller) {
        scroller.scrollTop = before
        const link = side.querySelector<HTMLElement>(
            'a.nav-tree__link[aria-current="page"]'
        )
        if (link && !isInView(link, scroller)) centerInScroller(link, scroller)
    }
    drawGutter(side)
}

// offsetTop is measured from the row's own list item, so the position comes from the boxes.
function centerInScroller(link: HTMLElement, scroller: HTMLElement) {
    const box = link.getBoundingClientRect()
    const area = scroller.getBoundingClientRect()
    const offset =
        scroller.scrollTop +
        (box.top - area.top) -
        (scroller.clientHeight - box.height) / 2
    scroller.scrollTop = Math.max(0, offset)
}

function isInView(link: HTMLElement, scroller: HTMLElement): boolean {
    const box = link.getBoundingClientRect()
    const area = scroller.getBoundingClientRect()
    return box.top >= area.top && box.bottom <= area.bottom
}

// Moving to another page of a section keeps the menu where the reader left it: the new page builds its own copy of the
// tree, so the position is kept for the visit and put back once the tree is complete.
const scrollPrefix = 'nav-scroll:'

function scrollerOf(side: HTMLElement): HTMLElement | null {
    return side.querySelector<HTMLElement>('.nav-side__scroll')
}

function scrollKey(side: HTMLElement): string | null {
    const id = side.querySelector('.nav-tree')?.id
    return id ? scrollPrefix + id : null
}

function readScroll(side: HTMLElement): number | null {
    const key = scrollKey(side)
    if (key === null) return null
    try {
        const stored = window.sessionStorage.getItem(key)
        return stored === null ? null : Number(stored)
    } catch {
        return null
    }
}

// The saved position wins unless it would hide the current page, which is then centred.
function settleScroll(side: HTMLElement, saved: number | null) {
    const scroller = scrollerOf(side)
    if (!scroller) return
    const link = side.querySelector<HTMLElement>(
        'a.nav-tree__link[aria-current="page"]'
    )
    if (saved !== null && Number.isFinite(saved)) {
        scroller.scrollTop = saved
        if (link && !isInView(link, scroller)) centerInScroller(link, scroller)
    } else if (link && !isInView(link, scroller)) {
        centerInScroller(link, scroller)
    }

    const key = scrollKey(side)
    if (key === null || scroller.dataset.navScrollBound !== undefined) return
    scroller.dataset.navScrollBound = ''
    scroller.addEventListener(
        'scroll',
        () => {
            try {
                window.sessionStorage.setItem(key, String(scroller.scrollTop))
            } catch {
                // storage unavailable: the position is not kept
            }
        },
        { passive: true }
    )
}

// On a narrow screen the sidebar is a drawer that opens from a checkbox. The tree follows the content in the markup, so
// the next Tab after opening would go into the article behind the scrim. Opening moves focus to the drawer itself, not
// to a control in it: the next Tab then reaches its first control, a search field does not raise a phone's keyboard,
// and the tree keeps its scroll position. Closing puts focus back on the checkbox, so the keyboard keeps its place.
// Focus has left the checkbox by then, so Escape closes the drawer from inside it.
// Above the breakpoint of patterns/layout.css the sidebar is always open and its checkbox only sits in the tab order.
const drawerBreakpoint = '(max-width: 860px)'
const isDrawer = () => window.matchMedia(drawerBreakpoint).matches

export function bindDrawerFocus() {
    document.addEventListener('change', ({ target: toggle }) => {
        if (
            !(toggle instanceof HTMLInputElement) ||
            toggle.id !== 'pages-nav-hamburger'
        )
            return
        const drawer = document.getElementById('pages-nav')
        if (!drawer || !isDrawer()) return
        if (toggle.checked) {
            drawer.tabIndex = -1
            drawer.focus({ preventScroll: true })
        } else if (drawer.contains(document.activeElement)) {
            toggle.focus()
        }
    })
    document.addEventListener('keydown', (event) => {
        if (event.key !== 'Escape' || event.isComposing) return
        const toggle = document.getElementById('pages-nav-hamburger')
        if (toggle instanceof HTMLInputElement && toggle.checked && isDrawer())
            // A click, as the reader would, so the change handler above puts focus back.
            toggle.click()
    })
}
