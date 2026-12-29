import { placeDocsBar, placeGlide, syncDocsBar } from './docs-bar'

const bar = (current: string) =>
    `<nav id="docs-bar"><a class="docs-bar__link" href="/a" ${current === 'a' ? 'aria-current="page"' : ''}>A</a><a class="docs-bar__link" href="/b" ${current === 'b' ? 'aria-current="page"' : ''}>B</a></nav>`

describe('docs bar sync', () => {
    beforeEach(() => {
        document.body.innerHTML = bar('a')
    })

    it('takes the current tab from the next page', () => {
        const changed = syncDocsBar(
            `<html><body>${bar('b')}<main></main></body></html>`
        )

        expect(changed).toBe(true)
        expect(
            document.querySelector('[aria-current="page"]')?.textContent
        ).toBe('B')
        expect(document.querySelectorAll('#docs-bar')).toHaveLength(1)
    })

    it('keeps the bar element and moves only the current mark when the links are the same', () => {
        const before = document.getElementById('docs-bar')

        syncDocsBar(`<html><body>${bar('b')}</body></html>`)

        expect(document.getElementById('docs-bar')).toBe(before)
        expect(document.querySelectorAll('[aria-current="page"]')).toHaveLength(
            1
        )
    })

    it('replaces the bar when its links differ', () => {
        const before = document.getElementById('docs-bar')

        syncDocsBar(
            `<html><body><nav id="docs-bar"><a class="docs-bar__link" href="/c" aria-current="page">C</a></nav></body></html>`
        )

        expect(document.getElementById('docs-bar')).not.toBe(before)
        expect(
            document.querySelector('[aria-current="page"]')?.textContent
        ).toBe('C')
    })

    it('binds the theme switch of the new bar so its choices apply', () => {
        const withSwitch = `<nav id="docs-bar"><div class="theme-switch"><input type="radio" name="theme" data-pref="theme" value="dark"><input type="radio" name="theme" data-pref="theme" value="light"></div></nav>`
        document.documentElement.removeAttribute('data-theme')
        localStorage.clear()
        syncDocsBar(`<html><body>${withSwitch}</body></html>`)

        const dark = document.querySelector<HTMLInputElement>(
            'input[value="dark"]'
        )!
        dark.checked = true
        dark.dispatchEvent(new Event('change'))

        expect(document.documentElement.dataset.theme).toBe('dark')
    })

    it('leaves the bar alone when the response has none', () => {
        const changed = syncDocsBar('<div>a search result</div>')

        expect(changed).toBe(false)
        expect(
            document.querySelector('[aria-current="page"]')?.textContent
        ).toBe('A')
    })
})

describe('docs bar on a phone', () => {
    const page = `<nav class="docs-bar" id="docs-bar"><div class="docs-bar__inner"><ul class="docs-bar__list"></ul><div class="docs-bar__actions"></div></div></nav>
        <div class="layout"><input class="layout__drawer-toggle" type="checkbox"><aside id="pages-nav"><div class="nav-side"></div></aside></div>`

    const width = (narrow: boolean) => {
        window.matchMedia = vi.fn().mockImplementation(() => ({
            matches: narrow,
            addEventListener: vi.fn(),
        })) as unknown as typeof window.matchMedia
    }

    it('moves the tabs and actions into the sheet, tabs first and actions last', () => {
        document.body.innerHTML = page
        width(true)
        placeDocsBar()

        expect(
            [...document.getElementById('pages-nav')!.children].map(
                (c) => c.className
            )
        ).toEqual(['docs-bar__list', 'nav-side', 'docs-bar__actions'])
    })

    it('puts them back into the bar when the window widens', () => {
        document.body.innerHTML = page
        width(true)
        placeDocsBar()
        width(false)
        placeDocsBar()

        expect(
            document.querySelector('.docs-bar__inner > .docs-bar__list')
        ).not.toBeNull()
        expect(
            document.querySelector('.docs-bar__inner > .docs-bar__actions')
        ).not.toBeNull()
    })

    it('uses a sheet of its own on a page without a sidebar', () => {
        document.body.innerHTML = `<nav class="docs-bar" id="docs-bar"><div class="docs-bar__inner"><label class="docs-bar__toggle"></label><ul class="docs-bar__list"></ul><div class="docs-bar__actions"></div></div></nav>
            <div class="layout layout--bands"><input class="layout__drawer-toggle" type="checkbox"></div>`
        width(true)
        placeDocsBar()

        const sheet = document.getElementById('docs-bar-sheet')!
        expect([...sheet.children].map((c) => c.className)).toEqual([
            'docs-bar__list',
            'docs-bar__actions',
        ])
        expect(
            document.querySelector<HTMLLabelElement>('.docs-bar__toggle')!
                .htmlFor
        ).toBe('docs-bar-sheet-toggle')
        expect(document.getElementById('docs-bar')!.dataset.sheet).toBe('own')
    })

    it('drops the tabs and actions of a bar that navigation replaced', () => {
        document.body.innerHTML = page
        width(true)
        placeDocsBar()
        const sheet = document.getElementById('pages-nav')!

        syncDocsBar(
            `<html><body>${page.split('<div class="layout">')[0]}</body></html>`
        )

        expect(sheet.querySelectorAll('.docs-bar__list')).toHaveLength(1)
        expect(sheet.querySelectorAll('.docs-bar__actions')).toHaveLength(1)
        width(false)
        placeDocsBar()
        expect(sheet.querySelector('.docs-bar__list')).toBeNull()
        expect(sheet.querySelector('.docs-bar__actions')).toBeNull()
    })
})

describe('placeGlide', () => {
    const sizes = {
        offsetWidth: 80,
        offsetHeight: 32,
        offsetLeft: 120,
        offsetTop: 8,
    }

    beforeEach(() => {
        for (const [name, value] of Object.entries(sizes))
            Object.defineProperty(HTMLElement.prototype, name, {
                configurable: true,
                get: () => value,
            })
        document.body.innerHTML = `<div class="docs-bar"><div class="docs-bar__inner"><ul class="docs-bar__list"><li><a class="docs-bar__link" href="/a">A</a></li><li><a class="docs-bar__link" href="/b" aria-current="page">B</a></li></ul></div></div>`
    })

    afterEach(() => {
        for (const name of Object.keys(sizes))
            delete (
                HTMLElement.prototype as unknown as Record<string, unknown>
            )[name]
    })

    it('puts the pill under the current tab', () => {
        placeGlide()
        const list = document.querySelector<HTMLElement>('.docs-bar__list')!
        expect(list.style.getPropertyValue('--glide-x')).toBe('120px')
        expect(list.style.getPropertyValue('--glide-w')).toBe('80px')
        expect(list.dataset.glide).toBe('placing')
    })

    it('leaves a bar without a current tab alone', () => {
        document
            .querySelector('[aria-current]')!
            .removeAttribute('aria-current')
        placeGlide()
        expect(
            document.querySelector<HTMLElement>('.docs-bar__list')!.dataset
                .glide
        ).toBeUndefined()
    })
})
