// Search for the docs. No search UI of ours is modal: on a site with the elastic.co masthead, Ctrl+K and every search button hand
// off to the masthead's site search, and the inline finder (ds/finder.ts) is the docs search everywhere else. This module holds
// the shared pieces: the docs search query, the result drawing, and the single place that decides where a search request goes.
// Hooks are data attributes, never styling classes.
import { apiPageSearchParams } from '../api-tree'
import { config } from '../config'
import { searchPagefind } from '../web-components/ModalSearch/pagefind'

// Results arrive ranked; grouping by section keeps that rank inside each group and orders groups by their best hit.
export function groupResults(
    results: SearchResult[]
): Array<{ title: string; results: SearchResult[] }> {
    const groups = new Map<string, SearchResult[]>()
    results.forEach((result) => {
        const title = result.parents[0]?.title ?? 'Results'
        groups.set(title, [...(groups.get(title) ?? []), result])
    })
    return Array.from(groups, ([title, items]) => ({ title, results: items }))
}

export interface SearchResult {
    url: string
    title: string
    description: string
    parents: Array<{ url: string; title: string }>
    deprecated?: boolean
}

export async function querySearch(
    term: string,
    signal?: AbortSignal
): Promise<SearchResult[]> {
    if (config.buildType === 'isolated') return searchPagefind(term)

    const params = new URLSearchParams({
        q: term,
        page: '1',
        ...apiPageSearchParams(location.pathname),
    })
    const response = await fetch(
        `${config.apiBasePath}/v1/navigation-search?${params}`,
        { signal }
    )
    if (!response.ok)
        throw new Error(`Search failed with status ${response.status}`)
    const data = (await response.json()) as { results?: SearchResult[] }
    return data.results ?? []
}

// Excerpts come with <mark> highlights. Parse them into an inert document and copy text only, so nothing from the index is ever
// inserted as HTML and any other markup is reduced to its text.
export function appendExcerpt(target: HTMLElement, excerpt: string) {
    target.replaceChildren()
    const { body } = new DOMParser().parseFromString(excerpt, 'text/html')
    body.childNodes.forEach((node) => {
        const text = node.textContent
        if (!text) return
        if (node instanceof Element && node.localName === 'mark') {
            const mark = document.createElement('mark')
            mark.textContent = text
            target.append(mark)
        } else {
            target.append(document.createTextNode(text))
        }
    })
}

export interface DrawOptions {
    groupClass: string
    idPrefix: string
}

// Draws results grouped by section from a server-provided row template, so every search surface shares one markup source.
export function drawResults(
    list: HTMLElement,
    template: HTMLTemplateElement,
    results: SearchResult[],
    options: DrawOptions
) {
    list.replaceChildren()
    let index = 0
    groupResults(results).forEach((group) => {
        const heading = document.createElement('li')
        heading.className = options.groupClass
        heading.setAttribute('role', 'presentation')
        heading.textContent = group.title
        list.append(heading)
        group.results.forEach((result) => {
            const item = (
                template.content.cloneNode(true) as DocumentFragment
            ).querySelector<HTMLElement>('li')!
            item.id = `${options.idPrefix}-${index++}`
            const link = item.querySelector<HTMLAnchorElement>('a')!
            link.href = result.url
            item.querySelector<HTMLElement>('[data-search-path]')!.textContent =
                result.parents.map((p) => p.title).join(' / ')
            item.querySelector<HTMLElement>(
                '[data-search-title]'
            )!.textContent = result.title
            if (result.deprecated) {
                item.querySelector<HTMLElement>(
                    '[data-search-deprecated]'
                )?.removeAttribute('hidden')
            }
            appendExcerpt(
                item.querySelector<HTMLElement>('[data-search-excerpt]')!,
                result.description ?? ''
            )
            list.append(item)
        })
    })
}

const siteSearchTrigger = '#elastic-nav [data-testid="search-trigger"]'

type SiteSearchElement = HTMLElement & { openSearch?: () => void }

function isTyping(target: EventTarget | null): boolean {
    return (
        target instanceof HTMLElement &&
        (target.isContentEditable ||
            /^(input|textarea|select)$/i.test(target.tagName))
    )
}

// A site with the elastic.co masthead has the masthead's search: it listens for Ctrl+K itself and opens from its search button.
export function hasSiteSearch(): boolean {
    return document.getElementById('elastic-nav') !== null
}

// Hands a search request to the masthead's site search. False when it is not there (yet), so the caller can search inline.
export function openSiteSearch(): boolean {
    const element = document.querySelector<SiteSearchElement>(
        'elastic-website-search'
    )
    if (typeof element?.openSearch === 'function') {
        element.openSearch()
        return true
    }
    const trigger = document.querySelector<HTMLElement>(siteSearchTrigger)
    if (!trigger) return false
    trigger.click()
    return true
}

// The inline docs search: the first visible finder that searches the whole site, else the first visible finder.
export function focusInlineSearch(): boolean {
    const inputs = Array.from(
        document.querySelectorAll<HTMLInputElement>('[data-finder-input]')
    ).filter((input) => !input.disabled && input.offsetParent !== null)
    const input =
        inputs.find(
            (candidate) =>
                candidate.closest<HTMLElement>('[data-finder]')?.dataset
                    .finderSource === 'site'
        ) ?? inputs[0]
    if (!input) return false
    input.focus()
    input.select()
    return true
}

// Anything that asks for a search: the masthead's site search where there is one, the inline field otherwise.
export function requestSearch(): boolean {
    return (hasSiteSearch() && openSiteSearch()) || focusInlineSearch()
}

// A search button on a page, such as the 404 page's. It is hidden until script can act on it.
export function initSearch(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLElement>(
            '[data-search-open]:not([data-search-bound])'
        )
        .forEach((trigger) => {
            trigger.dataset.searchBound = ''
            trigger.hidden = false
            trigger.addEventListener('click', () => requestSearch())
        })
}

let shortcutBound = false

// The one owner of the search keys. "/" focuses the inline field unless a field already has the keys. Ctrl+K is the masthead's
// where there is one (it listens itself, so this stays out of its way) and the inline field's everywhere else.
export function bindSearchShortcut() {
    if (shortcutBound) return
    shortcutBound = true
    document.addEventListener('keydown', (event) => {
        if (event.defaultPrevented) return
        const modifier = event.metaKey || event.ctrlKey
        const opensWithModifier = modifier && event.key.toLowerCase() === 'k'
        const opensWithSlash =
            event.key === '/' &&
            !modifier &&
            !event.altKey &&
            !isTyping(event.composedPath()[0])
        if (!opensWithModifier && !opensWithSlash) return
        if (opensWithModifier && hasSiteSearch()) return
        if (focusInlineSearch()) event.preventDefault()
    })
}
