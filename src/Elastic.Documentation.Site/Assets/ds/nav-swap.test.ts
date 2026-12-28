import { initNavSwap, layoutKind, navSurfaceKey, planSwap } from './nav-swap'

const page = (
    kind: string,
    tree: string,
    options: { mainId?: string; current?: string; heading?: string } = {}
) => `
<div id="main-container">
  <div class="layout ${kind}">
    <input class="layout__drawer-toggle" type="checkbox" id="pages-nav-hamburger">
    <div class="layout__main" ${options.mainId === '' ? '' : `id="${options.mainId ?? 'layout-main'}"`}>
      <main id="content-container">${options.current ?? 'a'}</main>
    </div>
    <aside class="layout__nav" id="pages-nav">
      <div class="nav-side" data-nav-side data-nav-heading="${options.heading ?? ''}">
        <nav class="nav-side__scroll"><ul class="nav-tree" id="nav-tree-${tree}">
          <li><a class="nav-tree__link" href="/docs/a">A</a></li>
          <li><a class="nav-tree__link" href="/docs/b">B</a></li>
        </ul></nav>
      </div>
    </aside>
  </div>
</div>`

function show(html: string) {
    document.body.innerHTML = html
}

const parse = (html: string) =>
    new DOMParser().parseFromString(html, 'text/html')

describe('navSurfaceKey and layoutKind', () => {
    it('reads the tree id and heading of the sidebar, and the layout modifiers', () => {
        const doc = parse(
            page('layout--bands layout--wash', 'x1', { heading: 'Guide' })
        )

        expect(navSurfaceKey(doc)).toBe('nav-tree-x1::Guide')
        expect(layoutKind(doc)).toBe('layout--bands layout--wash')
    })

    it('has no surface without a sidebar', () => {
        expect(
            navSurfaceKey(parse('<main class="layout layout--bands"></main>'))
        ).toBe('')
    })
})

describe('planSwap', () => {
    beforeEach(() => show(page('layout--three', 'x1')))

    it('swaps only the main area for another page of the same section', () => {
        expect(
            planSwap(
                document,
                page('layout--three', 'x1', { current: 'b' }),
                '/docs/b',
                '/docs/a'
            )
        ).toEqual({
            kind: 'main',
            id: 'layout-main',
        })
    })

    it('swaps everything when the sidebar differs', () => {
        expect(
            planSwap(
                document,
                page('layout--three', 'x2'),
                '/docs/b',
                '/docs/a'
            )
        ).toEqual({ kind: 'full' })
        expect(
            planSwap(
                document,
                page('layout--three', 'x1', { heading: 'Other' }),
                '/docs/b',
                '/docs/a'
            )
        ).toEqual({ kind: 'full' })
    })

    it('swaps everything when the layout kind differs', () => {
        expect(
            planSwap(
                document,
                page('layout--bands', 'x1'),
                '/docs/b',
                '/docs/a'
            )
        ).toEqual({ kind: 'full' })
    })

    it('swaps everything when the response has no main area, such as a landing page', () => {
        expect(
            planSwap(
                document,
                page('layout--three', 'x1', { mainId: '' }),
                '/docs/b',
                '/docs/a'
            )
        ).toEqual({
            kind: 'full',
        })
    })

    it('retargets API pages to #api-content-grid within one API', () => {
        show(page('layout--three', 'x1', { mainId: 'api-content-grid' }))

        expect(
            planSwap(
                document,
                page('layout--three', 'x1', { mainId: 'api-content-grid' }),
                '/api/kibana/operation/a',
                '/api/kibana/operation/b'
            )
        ).toEqual({ kind: 'main', id: 'api-content-grid' })
    })

    it('swaps everything when a link moves to another API version, which replaces the tree', () => {
        show(page('layout--three', 'x1', { mainId: 'api-content-grid' }))

        expect(
            planSwap(
                document,
                page('layout--three', 'x1', { mainId: 'api-content-grid' }),
                '/api/elasticsearch/v8/operation/a',
                '/api/elasticsearch/operation/a'
            )
        ).toEqual({ kind: 'full' })
    })
})

describe('initNavSwap', () => {
    function beforeSwap(detail: Record<string, unknown>) {
        const event = new CustomEvent('htmx:beforeSwap', { detail })
        document.dispatchEvent(event)
        return detail
    }

    beforeAll(() => initNavSwap())
    beforeEach(() => show(page('layout--three', 'x1')))

    it('retargets a boosted page swap to the main area', () => {
        const detail = beforeSwap({
            target: document.getElementById('main-container'),
            serverResponse: page('layout--three', 'x1', { current: 'b' }),
            pathInfo: { requestPath: '/docs/b' },
        })

        expect((detail.target as HTMLElement).id).toBe('layout-main')
        expect(detail.selectOverride).toBe('#layout-main')
    })

    it('leaves the whole container as the target for another section', () => {
        const detail = beforeSwap({
            target: document.getElementById('main-container'),
            serverResponse: page('layout--three', 'x2'),
            pathInfo: { requestPath: '/docs/b' },
        })

        expect((detail.target as HTMLElement).id).toBe('main-container')
        expect(detail.selectOverride).toBeUndefined()
    })

    it('leaves a swap that targets something else alone', () => {
        const other = document.createElement('div')
        const detail = beforeSwap({
            target: other,
            serverResponse: page('layout--three', 'x1'),
        })

        expect(detail.target).toBe(other)
        expect(detail.selectOverride).toBeUndefined()
    })

    it('moves the current mark in the kept sidebar after the swap and closes the drawer', () => {
        beforeSwap({
            target: document.getElementById('main-container'),
            serverResponse: page('layout--three', 'x1'),
            pathInfo: { requestPath: '/docs/b' },
        })
        const nav = document.getElementById('pages-nav')!
        const toggle = document.getElementById(
            'pages-nav-hamburger'
        ) as HTMLInputElement
        toggle.checked = true
        window.history.pushState({}, '', '/docs/b')
        document.dispatchEvent(new CustomEvent('htmx:afterSettle'))

        expect(nav.querySelector('[aria-current="page"]')?.textContent).toBe(
            'B'
        )
        expect(document.getElementById('pages-nav')).toBe(nav)
        expect(toggle.checked).toBe(false)
    })
})
