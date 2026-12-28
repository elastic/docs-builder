import {
    bindDrawerFocus,
    drawGutter,
    gutterPath,
    initNav,
    markCurrent,
} from './nav'
import htmx from 'htmx.org'

const tree = `
<div data-nav-side>
  <nav class="nav-side__scroll">
    <ul class="nav-tree">
      <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/start/">Start</a></li>
      <li class="nav-tree__group">
        <input type="checkbox" id="g1" data-nav-toggle>
        <div class="nav-tree__row"><a class="nav-tree__link" href="/docs/guide">Guide</a></div>
        <ul class="nav-tree__children">
          <li class="nav-tree__group">
            <input type="checkbox" id="g2" data-nav-toggle>
            <div class="nav-tree__row"><a class="nav-tree__link" href="/docs/guide/deep">Deep</a></div>
            <ul class="nav-tree__children">
              <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/guide/deep/page">Page</a></li>
            </ul>
          </li>
        </ul>
      </li>
    </ul>
  </nav>
</div>`

function goTo(path: string) {
    window.history.pushState({}, '', path)
}

describe('initNav', () => {
    beforeEach(() => {
        window.sessionStorage.clear()
        document.head.innerHTML = ''
        document.body.innerHTML = tree
    })

    it('marks the current page and opens every ancestor folder', () => {
        goTo('/docs/guide/deep/page')
        initNav()

        const current = document.querySelector('[aria-current="page"]')!
        expect(current.textContent).toBe('Page')
        expect(document.querySelector<HTMLInputElement>('#g1')!.checked).toBe(
            true
        )
        expect(document.querySelector<HTMLInputElement>('#g2')!.checked).toBe(
            true
        )
    })

    it('ignores a trailing slash when matching', () => {
        goTo('/docs/start')
        initNav()

        expect(
            document.querySelector('[aria-current="page"]')!.textContent
        ).toBe('Start')
    })

    it('prefers the active url from the page meta tag', () => {
        document.head.innerHTML =
            '<meta name="docs:nav-active" content="/docs/guide">'
        goTo('/somewhere/else')
        initNav()

        expect(
            document.querySelector('[aria-current="page"]')!.textContent
        ).toBe('Guide')
    })

    it('restores and persists folder state', () => {
        goTo('/docs/start')
        window.sessionStorage.setItem('nav-open:g1', '1')
        initNav()

        const g1 = document.querySelector<HTMLInputElement>('#g1')!
        expect(g1.checked).toBe(true)

        g1.checked = false
        g1.dispatchEvent(new Event('change'))
        expect(window.sessionStorage.getItem('nav-open:g1')).toBe('0')
    })

    it('moves the current marker when navigating inside the same tree', () => {
        goTo('/docs/start')
        initNav()
        goTo('/docs/guide')
        markCurrent(document)

        expect(document.querySelectorAll('[aria-current="page"]')).toHaveLength(
            1
        )
        expect(
            document.querySelector('[aria-current="page"]')!.textContent
        ).toBe('Guide')
    })

    it('does nothing when no link matches', () => {
        goTo('/docs/missing')

        expect(() => initNav()).not.toThrow()
        expect(document.querySelector('[aria-current="page"]')).toBeNull()
    })

    it('keeps the mark the server set when the page is shown under another address', () => {
        document.body.innerHTML = tree.replace(
            'href="/docs/guide/deep/page"',
            'href="/docs/guide/deep/page" aria-current="page"'
        )
        goTo('/style-guide/preview/nested')

        initNav()

        expect(
            document.querySelector('[aria-current="page"]')?.textContent
        ).toBe('Page')
    })
})

describe('bindDrawerFocus', () => {
    // The shell's order: the checkbox, the content, then the drawer.
    const shell = (toggleId = 'pages-nav-hamburger') => `
<input type="checkbox" id="${toggleId}">
<main><a href="/article" id="article-link">Article</a></main>
<aside id="pages-nav"><input type="search" id="filter"><button id="version">9.0</button><a href="/first" id="first">First</a></aside>`

    function toggle(checked: boolean) {
        const input = document.querySelector<HTMLInputElement>('input')!
        input.checked = checked
        input.dispatchEvent(new Event('change', { bubbles: true }))
        return input
    }

    // jsdom has no layout, so the viewport is a flag the tests set.
    function viewport(narrow: boolean) {
        window.matchMedia = ((query: string) =>
            ({
                matches: narrow,
                media: query,
            }) as MediaQueryList) as typeof window.matchMedia
    }

    beforeAll(bindDrawerFocus)
    beforeEach(() => viewport(true))

    it('moves focus to the drawer itself, not to a field in it, when it opens', () => {
        document.body.innerHTML = shell()

        toggle(true)

        expect(document.activeElement?.id).toBe('pages-nav')
    })

    it('puts focus back on the checkbox when the drawer closes with focus inside it', () => {
        document.body.innerHTML = shell()
        toggle(true)

        const input = toggle(false)

        expect(document.activeElement).toBe(input)
    })

    it('leaves focus alone when the drawer closes with focus elsewhere', () => {
        document.body.innerHTML = shell()
        toggle(true)
        document.getElementById('article-link')!.focus()

        toggle(false)

        expect(document.activeElement?.id).toBe('article-link')
    })

    it('ignores a checkbox that is not the drawer toggle', () => {
        document.body.innerHTML = shell('other')
        const input = document.querySelector<HTMLInputElement>('input')!
        input.focus()

        toggle(true)

        expect(document.activeElement).toBe(input)
    })

    it('leaves focus alone above the drawer breakpoint, where the sidebar is always open', () => {
        viewport(false)
        document.body.innerHTML = shell()
        const input = document.querySelector<HTMLInputElement>('input')!
        input.focus()

        toggle(true)

        expect(document.activeElement).toBe(input)
    })

    describe('Escape', () => {
        const escape = () =>
            document.dispatchEvent(
                new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })
            )

        it('closes the open drawer and puts focus back on the checkbox', () => {
            document.body.innerHTML = shell()
            const input = toggle(true)

            escape()

            expect(input.checked).toBe(false)
            expect(document.activeElement).toBe(input)
        })

        it('does nothing when the drawer is closed', () => {
            document.body.innerHTML = shell()
            const input = document.querySelector<HTMLInputElement>('input')!

            escape()

            expect(input.checked).toBe(false)
        })

        it('does nothing above the drawer breakpoint', () => {
            viewport(false)
            document.body.innerHTML = shell()
            const input = toggle(true)

            escape()

            expect(input.checked).toBe(true)
        })
    })
})

describe('gutter path', () => {
    const open = (id: string, checked: boolean) => {
        document.querySelector<HTMLInputElement>(`#${id}`)!.checked = checked
    }
    const stops = () =>
        gutterPath(document.querySelector('.nav-tree')!).map(
            ({ link, kind }) => `${link.textContent}:${kind}`
        )

    beforeEach(() => {
        window.sessionStorage.clear()
        document.head.innerHTML = ''
        document.body.innerHTML = tree
    })

    it('runs from the top-level ancestor down to the current page', () => {
        window.history.pushState({}, '', '/docs/guide/deep/page')
        initNav()

        expect(stops()).toEqual([
            'Guide:ancestor',
            'Deep:ancestor',
            'Page:current',
        ])
    })

    it('stops at the folded ancestor that hides the current page', () => {
        window.history.pushState({}, '', '/docs/guide/deep/page')
        initNav()
        open('g2', false)

        expect(stops()).toEqual(['Guide:ancestor', 'Deep:folded'])
    })

    it('has no path for a top-level current page', () => {
        window.history.pushState({}, '', '/docs/start')
        initNav()

        expect(stops()).toEqual([])
    })

    it('draws one dot per stop, each a link to its page, and none without a path', () => {
        window.history.pushState({}, '', '/docs/guide/deep/page')
        initNav()
        const side = document.querySelector<HTMLElement>('[data-nav-side]')!

        const dots =
            side.querySelectorAll<HTMLAnchorElement>('.nav-gutter__dot')
        expect(Array.from(dots).map((d) => d.getAttribute('href'))).toEqual([
            '/docs/guide',
            '/docs/guide/deep',
            '/docs/guide/deep/page',
        ])
        expect(side.querySelectorAll('.nav-gutter__line')).toHaveLength(1)

        window.history.pushState({}, '', '/docs/start')
        markCurrent(side)
        drawGutter(side)
        expect(side.querySelector('.nav-gutter')).toBeNull()
    })

    it('has no path when the current page is a top-level folder', () => {
        window.history.pushState({}, '', '/docs/guide')
        initNav()

        expect(stops()).toEqual([])
    })
})

describe('island title', () => {
    beforeEach(() => {
        window.sessionStorage.clear()
        document.head.innerHTML = ''
        document.body.innerHTML = `
<aside id="pages-nav">
  <div class="rail-head"><a class="rail-head__title" data-rail-title href="/docs/es/">Elasticsearch</a></div>
  <div data-nav-side>
    <nav class="nav-side__scroll"><ul class="nav-tree">
      <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/es/start">Start</a></li>
    </ul></nav>
  </div>
</aside>`
    })

    it('marks the title as current on the island index and nothing in the tree', () => {
        window.history.pushState({}, '', '/docs/es')
        initNav()

        expect(
            document.querySelector('[aria-current="page"]')!.textContent
        ).toBe('Elasticsearch')
        expect(
            document.querySelector('.nav-tree [aria-current="page"]')
        ).toBeNull()
    })

    it('moves the mark to the tree when another page is current', () => {
        window.history.pushState({}, '', '/docs/es/start')
        initNav()

        expect(
            document.querySelector('[aria-current="page"]')!.textContent
        ).toBe('Start')
        expect(
            document.querySelector('[data-rail-title][aria-current]')
        ).toBeNull()
    })
})

describe('initNav with a published tree', () => {
    const rows = `
      <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/start/">Start</a></li>
      <li class="nav-tree__group">
        <input type="checkbox" id="g1" data-nav-toggle>
        <div class="nav-tree__row"><a class="nav-tree__link" href="/docs/guide">Guide</a></div>
        <ul class="nav-tree__children">
          <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/guide/page">Page</a></li>
        </ul>
      </li>`

    function core(src: string) {
        document.body.innerHTML = `
<div data-nav-side>
  <nav class="nav-side__scroll">
    <ul class="nav-tree" data-nav-src="${src}">
      <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/start/">Start</a></li>
      <li class="nav-tree__group">
        <input type="checkbox" id="g1" data-nav-toggle>
        <div class="nav-tree__row"><a class="nav-tree__link" href="/docs/guide">Guide</a></div>
        <ul class="nav-tree__children"></ul>
      </li>
    </ul>
  </nav>
</div>`
    }

    beforeEach(() => {
        window.sessionStorage.clear()
        document.head.innerHTML = ''
        vi.stubGlobal(
            'fetch',
            vi.fn(async () => new Response(rows, { status: 200 }))
        )
    })

    afterEach(() => {
        vi.unstubAllGlobals()
    })

    it('fills the rest of the tree, then marks the current page and opens its folders', async () => {
        core('/docs/_nav/first.html')
        window.history.pushState({}, '', '/docs/guide/page')
        initNav()

        await vi.waitFor(() =>
            expect(
                document.querySelector('[aria-current="page"]')?.textContent
            ).toBe('Page')
        )
        expect(document.querySelector<HTMLInputElement>('#g1')!.checked).toBe(
            true
        )
        expect(
            document.querySelector('.nav-tree')!.hasAttribute('data-nav-src')
        ).toBe(false)
    })

    it('tells htmx about the rows it filled, so their links are boosted', async () => {
        const process = vi.spyOn(htmx, 'process')
        core('/docs/_nav/third.html')
        window.history.pushState({}, '', '/docs/start')
        initNav()

        await vi.waitFor(() => expect(process).toHaveBeenCalled())
        expect(process).toHaveBeenCalledWith(
            document.querySelector('.nav-tree')
        )
        process.mockRestore()
    })

    it('fills a tree it has already fetched without fetching again', async () => {
        core('/docs/_nav/second.html')
        window.history.pushState({}, '', '/docs/start')
        initNav()
        await vi.waitFor(() =>
            expect(
                document
                    .querySelector('.nav-tree')!
                    .hasAttribute('data-nav-src')
            ).toBe(false)
        )
        expect(fetch).toHaveBeenCalledTimes(1)

        core('/docs/_nav/second.html')
        initNav()

        expect(document.querySelectorAll('.nav-tree__link')).toHaveLength(3)
        expect(fetch).toHaveBeenCalledTimes(1)
    })

    it('keeps the folders of the page when the file is not there', async () => {
        vi.stubGlobal(
            'fetch',
            vi.fn(async () => new Response('', { status: 404 }))
        )
        core('/docs/_nav/missing.html')
        window.history.pushState({}, '', '/docs/start')
        initNav()
        await Promise.resolve()
        await Promise.resolve()

        expect(document.querySelectorAll('.nav-tree__link')).toHaveLength(2)
        expect(
            document.querySelector('.nav-tree')!.hasAttribute('data-nav-src')
        ).toBe(true)
    })
})

describe('initNav scroll position', () => {
    const body = `
<div data-nav-side>
  <nav class="nav-side__scroll">
    <ul class="nav-tree" id="nav-tree-kept">
      <li class="nav-tree__item"><a class="nav-tree__link" href="/docs/start/">Start</a></li>
    </ul>
  </nav>
</div>`

    beforeEach(() => {
        window.sessionStorage.clear()
        document.head.innerHTML = ''
        document.body.innerHTML = body
        window.history.pushState({}, '', '/docs/start')
    })

    it('puts the menu back where the reader left it', () => {
        window.sessionStorage.setItem('nav-scroll:nav-tree-kept', '120')
        initNav()

        expect(
            document.querySelector<HTMLElement>('.nav-side__scroll')!.scrollTop
        ).toBe(120)
    })

    it('keeps the position the reader scrolls to', () => {
        initNav()
        const scroller =
            document.querySelector<HTMLElement>('.nav-side__scroll')!
        scroller.scrollTop = 75
        scroller.dispatchEvent(new Event('scroll'))

        expect(window.sessionStorage.getItem('nav-scroll:nav-tree-kept')).toBe(
            '75'
        )
    })
})
