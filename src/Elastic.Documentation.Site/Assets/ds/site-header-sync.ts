// The site header sits above #main-container, so a boosted navigation does not swap it. The Codex home has a bare header and its
// inner pages a full one, so when the destination's header differs in kind the response's header takes the place of ours.
// The response is a whole page; a partial one, such as a search result, has no header and leaves ours alone.
export function syncSiteHeader(
    html: string,
    bind: (header: HTMLElement) => void
): boolean {
    const current = document.getElementById('site-header')
    if (!current) return false
    const next = new DOMParser()
        .parseFromString(html, 'text/html')
        .getElementById('site-header')
    if (!next || next.className === current.className) return false
    current.replaceWith(next)
    bind(next)
    return true
}

export function initSiteHeaderSync(bind: (header: HTMLElement) => void) {
    document.addEventListener('htmx:afterSwap', (event) => {
        const xhr = (event as CustomEvent<{ xhr?: XMLHttpRequest }>).detail?.xhr
        if (xhr && typeof xhr.responseText === 'string')
            syncSiteHeader(xhr.responseText, bind)
    })
}
