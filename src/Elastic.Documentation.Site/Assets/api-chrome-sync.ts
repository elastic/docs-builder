import htmx from 'htmx.org'

// Boosted API navigation can leave chrome outside the swapped region stale. The response carries the chrome
// for the new page, so the parts that change per page are copied over.

// A swap of #api-content-grid leaves the version picker linking to the first page loaded. htmx reads a boosted
// link's href once, when it processes the link, so the picker is replaced and processed again. Rewriting the
// href would show the new page and still request the old one.
export function syncApiVersionSwitcher(html: string): boolean {
    const current = document.getElementById('api-version-switcher')
    if (!current) return false
    const next = new DOMParser()
        .parseFromString(html, 'text/html')
        .getElementById('api-version-switcher')
    if (!next) return false

    current.replaceWith(next)
    htmx.process(next)
    return true
}

// The isolated header is hx-preserve'd and shows the API's title, so a move to another API leaves the old title.
export function syncIsolatedHeaderTitle(html: string): boolean {
    const current = document.querySelector(
        '#isolated-header elastic-docs-header'
    )
    if (!current) return false
    const title = new DOMParser()
        .parseFromString(html, 'text/html')
        .querySelector('#isolated-header elastic-docs-header')
        ?.getAttribute('title')
    if (title == null || title === current.getAttribute('title')) return false
    current.setAttribute('title', title)
    return true
}

// The wide layout is a class on <body>, which a boosted swap leaves as the first page loaded it, so a move
// between the catalog and an API page would keep the old width.
export function syncLayoutWidth(html: string): boolean {
    const next = new DOMParser().parseFromString(html, 'text/html').body
    if (!next) return false
    const wide = next.classList.contains('layout-full')
    if (document.body.classList.contains('layout-full') === wide) return false
    document.body.classList.toggle('layout-full', wide)
    return true
}

export function initApiChromeSync() {
    document.addEventListener('htmx:afterSwap', (event) => {
        const xhr = (event as CustomEvent<{ xhr?: XMLHttpRequest }>).detail?.xhr
        if (!xhr || typeof xhr.responseText !== 'string') return
        syncApiVersionSwitcher(xhr.responseText)
        syncIsolatedHeaderTitle(xhr.responseText)
        syncLayoutWidth(xhr.responseText)
    })
}
