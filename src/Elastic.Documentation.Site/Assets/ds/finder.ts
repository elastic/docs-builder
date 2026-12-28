// The finder: a search field whose matches list beside it. It asks the navigation search for one type of page and follows a
// result with a normal link, so the page swap and the history work as for any other link. Hooks are data attributes.
import { apiPageSearchParams } from '../api-tree'
import { config } from '../config'
import { appendExcerpt } from './search'

export interface FinderResult {
    url: string
    title: string
    parents: Array<{ url: string; title: string }>
    routes?: Array<{ path: string; methods: string[] }>
}

const debounceMs = 200

const methodTone: Record<string, string> = {
    get: 'info',
    post: 'success',
    put: 'warning',
    patch: 'important',
    delete: 'danger',
}

export async function queryFinder(
    term: string,
    type: string,
    signal?: AbortSignal
): Promise<FinderResult[]> {
    const params = new URLSearchParams({
        q: term,
        page: '1',
        ...apiPageSearchParams(location.pathname),
    })
    if (type !== 'all') params.set('type', type)
    const response = await fetch(
        `${config.apiBasePath}/v1/navigation-search?${params}`,
        { signal }
    )
    if (!response.ok)
        throw new Error(`Search failed with status ${response.status}`)
    const data = (await response.json()) as { results?: FinderResult[] }
    return data.results ?? []
}

function methodBadge(method: string): HTMLElement {
    const badge = document.createElement('span')
    const tone = methodTone[method.toLowerCase()]
    badge.className = `badge ${tone ? `badge--${tone} ` : ''}method method--sm`
    badge.textContent = method.toUpperCase()
    return badge
}

class Finder {
    private readonly input: HTMLInputElement
    private readonly panel: HTMLElement
    private readonly status: HTMLElement
    private readonly list: HTMLElement
    private readonly template: HTMLTemplateElement
    private readonly type: string
    private timer = 0
    private controller: AbortController | null = null
    private active = -1

    constructor(private readonly root: HTMLElement) {
        this.input = root.querySelector<HTMLInputElement>(
            '[data-finder-input]'
        )!
        this.panel = root.querySelector<HTMLElement>('[data-finder-panel]')!
        this.status = root.querySelector<HTMLElement>('[data-finder-status]')!
        this.list = root.querySelector<HTMLElement>('[data-finder-results]')!
        this.template = root.querySelector<HTMLTemplateElement>(
            'template[data-finder-result]'
        )!
        this.type = root.dataset.finderType ?? 'all'

        this.input.disabled = false
        this.input.addEventListener('input', () => this.schedule())
        this.input.addEventListener('keydown', (event) => this.keydown(event))
        this.input.addEventListener('focus', () => {
            if (this.list.children.length > 0 || this.status.textContent)
                this.open()
        })
        document.addEventListener('click', (event) => {
            if (!root.contains(event.target as Node)) this.close()
        })
        // Following a result moves to its page: the panel is no use there.
        this.list.addEventListener('click', (event) => {
            if ((event.target as Element).closest('a')) this.close()
        })
        window.addEventListener('resize', () => this.place())
        document.addEventListener('keydown', (event) => this.shortcut(event))
    }

    // The shortcut named on the field focuses it, unless a field already has the keys.
    private shortcut(event: KeyboardEvent) {
        if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey)
            return
        const target = event.target as HTMLElement | null
        if (target?.closest('input, textarea, select, [contenteditable]'))
            return
        if (this.input.offsetParent === null) return
        event.preventDefault()
        this.input.focus()
        this.input.select()
    }

    private open() {
        if (!this.panel.matches(':popover-open')) this.panel.showPopover()
        this.place()
        this.input.setAttribute('aria-expanded', 'true')
    }

    private close() {
        if (this.panel.matches(':popover-open')) this.panel.hidePopover()
        this.input.setAttribute('aria-expanded', 'false')
    }

    // A popover is in the top layer, so it is placed in the window, under the field and kept inside it.
    private place() {
        if (!this.panel.matches(':popover-open')) return
        const field = this.input
            .closest('.finder__field')!
            .getBoundingClientRect()
        const width = this.panel.offsetWidth
        const left = Math.max(
            8,
            Math.min(field.left, window.innerWidth - width - 8)
        )
        this.panel.style.top = `${field.bottom + 6}px`
        this.panel.style.left = `${left}px`
    }

    private schedule() {
        window.clearTimeout(this.timer)
        const term = this.input.value.trim()
        if (!term) {
            this.controller?.abort()
            this.list.replaceChildren()
            this.status.textContent = ''
            this.close()
            return
        }
        this.timer = window.setTimeout(() => void this.run(term), debounceMs)
    }

    private async run(term: string) {
        this.controller?.abort()
        this.controller = new AbortController()
        this.status.textContent = 'Searching…'
        this.open()
        try {
            const results = await queryFinder(
                term,
                this.type,
                this.controller.signal
            )
            if (this.input.value.trim() !== term) return
            this.render(results)
        } catch (error) {
            if ((error as Error).name === 'AbortError') return
            this.list.replaceChildren()
            this.status.textContent = 'Search is unavailable right now.'
        }
    }

    private render(results: FinderResult[]) {
        this.list.replaceChildren()
        this.active = -1
        this.status.textContent = results.length === 0 ? 'No results.' : ''
        results.forEach((result, index) => {
            const item = (
                this.template.content.cloneNode(true) as DocumentFragment
            ).querySelector<HTMLElement>('li')!
            item.id = `${this.list.id}-${index}`
            item.setAttribute('aria-selected', 'false')
            item.querySelector<HTMLAnchorElement>('a')!.href = result.url
            item.querySelector<HTMLElement>('[data-finder-path]')!.textContent =
                result.parents
                    .slice(1)
                    .map((p) => p.title)
                    .join(' / ')
            appendExcerpt(
                item.querySelector<HTMLElement>('[data-finder-title]')!,
                result.title
            )
            const route = result.routes?.[0]
            if (route) {
                const holder = item.querySelector<HTMLElement>(
                    '[data-finder-route]'
                )!
                holder.hidden = false
                holder
                    .querySelector<HTMLElement>('[data-finder-method]')!
                    .replaceWith(methodBadge(route.methods[0] ?? ''))
                holder.querySelector<HTMLElement>(
                    '[data-finder-route-path]'
                )!.textContent = route.path
            }
            item.querySelector<HTMLElement>('[data-finder-go]')!.textContent =
                `Go to ${route ? 'operation' : 'page'}`
            this.list.append(item)
        })
        this.select(results.length > 0 ? 0 : -1)
        this.place()
    }

    private select(index: number) {
        const items = Array.from(this.list.children) as HTMLElement[]
        this.active =
            items.length === 0 ? -1 : (index + items.length) % items.length
        items.forEach((item, i) =>
            item.setAttribute('aria-selected', String(i === this.active))
        )
        const current = items[this.active]
        if (current) {
            this.input.setAttribute('aria-activedescendant', current.id)
            current.scrollIntoView({ block: 'nearest' })
        } else this.input.removeAttribute('aria-activedescendant')
    }

    private keydown(event: KeyboardEvent) {
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault()
            if (!this.panel.matches(':popover-open')) this.open()
            this.select(this.active + (event.key === 'ArrowDown' ? 1 : -1))
        } else if (event.key === 'Enter') {
            const link = this.list.children[this.active]?.querySelector('a')
            if (link) {
                event.preventDefault()
                link.click()
            }
        } else if (event.key === 'Escape') {
            this.close()
            this.input.blur()
        }
    }
}

export function initFinders(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLElement>('[data-finder]:not([data-finder-bound])')
        .forEach((root) => {
            root.dataset.finderBound = ''
            new Finder(root)
        })
}
