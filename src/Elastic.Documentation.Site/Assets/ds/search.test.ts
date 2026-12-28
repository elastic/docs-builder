import {
    appendExcerpt,
    groupResults,
    initSearch,
    bindSearchShortcut,
    querySearch,
} from './search'
import type { Mock } from 'vitest'

vi.mock('../config', () => ({
    config: {
        buildType: 'assembler',
        apiBasePath: '/docs/_api',
        rootPath: '/docs',
    },
}))
vi.mock('../web-components/ModalSearch/pagefind', () => ({
    searchPagefind: vi.fn(),
}))

const results = {
    results: [
        {
            url: '/docs/a',
            title: 'Alpha',
            description: 'about <mark>alpha</mark> things',
            parents: [{ title: 'Docs', url: '/docs' }],
        },
        {
            url: '/docs/b',
            title: 'Beta',
            description: 'plain text',
            parents: [],
            deprecated: true,
        },
    ],
}

describe('appendExcerpt', () => {
    it('turns mark tags into mark elements and keeps the rest as text', () => {
        const target = document.createElement('span')
        appendExcerpt(target, 'about <mark>alpha</mark> things')

        expect(target.querySelector('mark')!.textContent).toBe('alpha')
        expect(target.textContent).toBe('about alpha things')
    })

    it('never parses other markup from the index', () => {
        const target = document.createElement('span')
        appendExcerpt(target, '<img src=x onerror=alert(1)> <mark>hit</mark>')

        expect(target.querySelector('img')).toBeNull()
        expect(target.querySelector('mark')!.textContent).toBe('hit')
    })

    it('reduces nested and malformed markup to its text', () => {
        const target = document.createElement('span')
        appendExcerpt(
            target,
            '<<script>script>alert(1)</script> <b>bold</b> <mark>hit <i>it</i></mark>'
        )

        expect(target.querySelector('script')).toBeNull()
        expect(target.querySelector('b')).toBeNull()
        expect(target.querySelector('i')).toBeNull()
        expect(target.querySelector('mark')!.textContent).toBe('hit it')
        expect(target.textContent).toContain('bold')
    })
})

function finder(source?: 'site') {
    const root = document.createElement('div')
    root.setAttribute('data-finder', '')
    if (source) root.setAttribute('data-finder-source', source)
    const input = document.createElement('input')
    input.setAttribute('data-finder-input', '')
    // jsdom has no layout: a field is visible when it has an offset parent.
    Object.defineProperty(input, 'offsetParent', { get: () => document.body })
    root.append(input)
    document.body.append(root)
    return input
}

function masthead(search?: { openSearch?: () => void; trigger?: boolean }) {
    document.body.insertAdjacentHTML(
        'beforeend',
        '<div id="elastic-nav"><button data-testid="search-trigger">Search</button></div>'
    )
    const trigger = document.querySelector<HTMLButtonElement>(
        '[data-testid="search-trigger"]'
    )!
    if (search?.trigger === false) trigger.remove()
    if (search?.openSearch) {
        const element = document.createElement('elastic-website-search')
        ;(element as HTMLElement & { openSearch: () => void }).openSearch =
            search.openSearch
        document.body.append(element)
    }
    return trigger
}

const press = (
    init: KeyboardEventInit,
    target: EventTarget = document.body
) => {
    const event = new KeyboardEvent('keydown', {
        bubbles: true,
        cancelable: true,
        composed: true,
        ...init,
    })
    target.dispatchEvent(event)
    return event
}

describe('search requests', () => {
    let showModal: Mock

    beforeEach(() => {
        document.body.innerHTML =
            '<button data-search-open hidden>Search</button>'
        showModal = vi.fn()
        HTMLDialogElement.prototype.showModal = showModal
        initSearch()
        bindSearchShortcut()
    })

    afterEach(() => {
        delete (HTMLDialogElement.prototype as Partial<HTMLDialogElement>)
            .showModal
    })

    const trigger = () =>
        document.querySelector<HTMLButtonElement>('[data-search-open]')!

    it('reveals a search button once script can act on it', () => {
        expect(trigger().hidden).toBe(false)
    })

    describe('on an assembled site', () => {
        it('hands the search button to the masthead search element', () => {
            const openSearch = vi.fn()
            masthead({ openSearch })
            const field = finder('site')

            trigger().click()

            expect(openSearch).toHaveBeenCalledOnce()
            expect(document.activeElement).not.toBe(field)
        })

        it('falls back to the masthead search button when the element is not loaded', () => {
            const button = masthead()
            const click = vi.fn()
            button.addEventListener('click', click)

            trigger().click()

            expect(click).toHaveBeenCalledOnce()
        })

        it('searches inline when the masthead has no search to hand off to', () => {
            masthead({ trigger: false })
            const field = finder('site')

            trigger().click()

            expect(document.activeElement).toBe(field)
        })

        it('leaves Ctrl+K to the masthead', () => {
            const openSearch = vi.fn()
            masthead({ openSearch })
            const field = finder('site')

            const event = press({ key: 'k', ctrlKey: true })

            expect(event.defaultPrevented).toBe(false)
            expect(openSearch).not.toHaveBeenCalled()
            expect(document.activeElement).not.toBe(field)
        })

        it('still keeps "/" for the inline field', () => {
            masthead({ openSearch: vi.fn() })
            const field = finder('site')

            const event = press({ key: '/' })

            expect(event.defaultPrevented).toBe(true)
            expect(document.activeElement).toBe(field)
        })
    })

    describe('on an isolated or codex site', () => {
        it('focuses the inline field from the search button', () => {
            const field = finder('site')

            trigger().click()

            expect(document.activeElement).toBe(field)
        })

        it.each([
            ['Ctrl+K', { key: 'k', ctrlKey: true }],
            ['Cmd+K', { key: 'K', metaKey: true }],
            ['/', { key: '/' }],
        ])('focuses the inline field on %s', (_, init) => {
            const field = finder('site')

            const event = press(init)

            expect(event.defaultPrevented).toBe(true)
            expect(document.activeElement).toBe(field)
        })
    })

    describe('the "/" key', () => {
        it('prefers the docs search over another finder', () => {
            finder()
            const docs = finder('site')

            press({ key: '/' })

            expect(document.activeElement).toBe(docs)
        })

        it('leaves the key to a field that is being typed into', () => {
            const typing = document.createElement('input')
            document.body.append(typing)
            finder('site')
            typing.focus()

            const event = press({ key: '/' }, typing)

            expect(event.defaultPrevented).toBe(false)
            expect(document.activeElement).toBe(typing)
        })
    })

    it('never opens a modal dialog', () => {
        finder('site')
        masthead({ openSearch: vi.fn() })

        trigger().click()
        press({ key: 'k', ctrlKey: true })
        press({ key: '/' })

        expect(showModal).not.toHaveBeenCalled()
    })
})

describe('groupResults', () => {
    const hit = (title: string, section?: string) => ({
        url: `/${title}`,
        title,
        description: '',
        parents: section ? [{ url: '/s', title: section }] : [],
    })

    it('groups by section, keeping rank within and first appearance across groups', () => {
        const groups = groupResults([
            hit('a', 'Guides'),
            hit('b', 'APIs'),
            hit('c', 'Guides'),
            hit('d'),
        ])

        expect(groups.map((g) => g.title)).toEqual([
            'Guides',
            'APIs',
            'Results',
        ])
        expect(groups[0].results.map((r) => r.title)).toEqual(['a', 'c'])
    })
})

describe('querySearch scope', () => {
    let fetchMock: Mock

    beforeEach(() => {
        fetchMock = vi.fn(async () => ({
            ok: true,
            json: async () => results,
        }))
        global.fetch = fetchMock as unknown as typeof fetch
    })

    const urlOn = async (path: string) => {
        history.pushState(null, '', path)
        await querySearch('alpha')
        return fetchMock.mock.calls[0][0]
    }

    it('sends the api key and version tree on a versioned API path', async () => {
        expect(await urlOn('/docs/api/elasticsearch/v8/operation/x')).toBe(
            '/docs/_api/v1/navigation-search?q=alpha&page=1&api_key=elasticsearch&api_tree=8'
        )
    })

    it('sends the api key alone on a next path, which is not indexed', async () => {
        expect(await urlOn('/docs/api/elasticsearch/next/group/x')).toBe(
            '/docs/_api/v1/navigation-search?q=alpha&page=1&api_key=elasticsearch'
        )
    })

    it('sends the api key alone on the unversioned API path', async () => {
        expect(await urlOn('/docs/api/elasticsearch/operation/x')).toBe(
            '/docs/_api/v1/navigation-search?q=alpha&page=1&api_key=elasticsearch'
        )
    })

    it('sends no scope on a markdown page', async () => {
        expect(await urlOn('/docs/get-started')).toBe(
            '/docs/_api/v1/navigation-search?q=alpha&page=1'
        )
    })
})
