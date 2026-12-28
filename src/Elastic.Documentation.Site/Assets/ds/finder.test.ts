import { initFinders, queryFinder } from './finder'

const answer = {
    results: [
        {
            url: '/docs/api/elasticsearch/operation/operation-create',
            title: '<mark>Create</mark> a thing',
            parents: [
                { url: '/docs', title: 'Docs' },
                { url: '/docs/api', title: 'APIs' },
            ],
            routes: [{ path: '/things', methods: ['post'] }],
        },
        {
            url: '/docs/api/elasticsearch',
            title: 'Elasticsearch',
            parents: [{ url: '/docs', title: 'Docs' }],
        },
    ],
}

function respond(body: unknown, ok = true) {
    const fetchMock = vi.fn(async () => ({
        ok,
        status: ok ? 200 : 500,
        json: async () => body,
    }))
    vi.stubGlobal('fetch', fetchMock)
    return fetchMock
}

describe('queryFinder', () => {
    afterEach(() => vi.unstubAllGlobals())

    it('asks the navigation search for the term, the type and the API of the page', async () => {
        const fetchMock = respond(answer)
        history.pushState({}, '', '/docs/api/elasticsearch/')

        const results = await queryFinder('create', 'api')

        const url = String((fetchMock.mock.calls[0] as unknown[])[0])
        expect(url).toContain('/v1/navigation-search?')
        expect(url).toContain('q=create')
        expect(url).toContain('type=api')
        expect(results).toHaveLength(2)
    })

    it('leaves the type out when it asks for every type', async () => {
        const fetchMock = respond(answer)

        await queryFinder('create', 'all')

        expect(String((fetchMock.mock.calls[0] as unknown[])[0])).not.toContain(
            'type='
        )
    })

    it('fails when the search does', async () => {
        respond({}, false)

        await expect(queryFinder('create', 'api')).rejects.toThrow('status 500')
    })
})

describe('initFinders', () => {
    beforeEach(() => {
        vi.useFakeTimers()
        document.body.innerHTML = `
<div data-finder data-finder-type="api">
  <div class="finder__field"><input data-finder-input disabled></div>
  <div data-finder-panel>
    <p data-finder-status></p>
    <ol id="f-results" data-finder-results></ol>
    <template data-finder-result>
      <li><a href="#"><span data-finder-path></span><span data-finder-title></span>
        <span data-finder-route hidden><span data-finder-method></span><code data-finder-route-path></code></span></a>
        <span data-finder-go></span></li>
    </template>
  </div>
</div>`
        const panel = document.querySelector<HTMLElement>(
            '[data-finder-panel]'
        )!
        let open = false
        panel.showPopover = () => (open = true)
        panel.hidePopover = () => (open = false)
        panel.matches = ((selector: string) =>
            selector === ':popover-open' && open) as typeof panel.matches
        Element.prototype.scrollIntoView = vi.fn()
        respond(answer)
        initFinders()
    })

    afterEach(() => {
        vi.useRealTimers()
        vi.unstubAllGlobals()
    })

    async function type(term: string) {
        const input = document.querySelector<HTMLInputElement>(
            '[data-finder-input]'
        )!
        input.value = term
        input.dispatchEvent(new Event('input'))
        await vi.advanceTimersByTimeAsync(300)
        return input
    }

    it('enables the field and lists the results with method badge, route and the hint', async () => {
        const input = await type('create')

        expect(input.disabled).toBe(false)
        const items = document.querySelectorAll('[data-finder-results] li')
        expect(items).toHaveLength(2)
        expect(items[0]!.querySelector('mark')?.textContent).toBe('Create')
        expect(items[0]!.querySelector('.method')?.textContent).toBe('POST')
        expect(items[0]!.textContent).toContain('/things')
        expect(items[0]!.textContent).toContain('Go to operation')
        expect(items[1]!.textContent).toContain('Go to page')
        expect(items[0]!.getAttribute('aria-selected')).toBe('true')
    })

    it('moves the selection with the arrow keys and wraps', async () => {
        const input = await type('create')

        input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }))
        const items = document.querySelectorAll('[data-finder-results] li')
        expect(items[1]!.getAttribute('aria-selected')).toBe('true')
        input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }))
        expect(items[0]!.getAttribute('aria-selected')).toBe('true')
    })

    it('says so when nothing matches', async () => {
        respond({ results: [] })

        await type('nothing')

        expect(
            document.querySelector('[data-finder-status]')!.textContent
        ).toBe('No results.')
    })
})
