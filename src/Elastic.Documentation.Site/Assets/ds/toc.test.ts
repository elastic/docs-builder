import { initToc } from './toc'

function setup() {
    document.body.innerHTML = `
    <nav data-toc>
      <a data-toc-link href="#one">One</a>
      <a data-toc-link href="#two">Two</a>
    </nav>
    <h2 id="one">One</h2><h2 id="two">Two</h2>`
    const rect = (top: number) => ({ top }) as DOMRect
    document.getElementById('one')!.getBoundingClientRect = () => rect(-300)
    document.getElementById('two')!.getBoundingClientRect = () => rect(2000)
}

describe('initToc', () => {
    beforeEach(() => {
        Object.defineProperty(document.documentElement, 'scrollHeight', {
            value: 5000,
            configurable: true,
        })
        Object.defineProperty(window, 'innerHeight', {
            value: 800,
            configurable: true,
        })
        window.requestAnimationFrame = (cb: FrameRequestCallback) => {
            cb(0)
            return 0
        }
    })

    it('marks the heading above the activation line', () => {
        setup()
        initToc()

        expect(
            document
                .querySelector('[href="#one"]')!
                .getAttribute('aria-current')
        ).toBe('location')
        expect(
            document
                .querySelector('[href="#two"]')!
                .hasAttribute('aria-current')
        ).toBe(false)
    })

    it('moves the mark as the page scrolls', () => {
        setup()
        initToc()
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 100 }) as DOMRect
        window.dispatchEvent(new Event('scroll'))

        expect(
            document
                .querySelector('[href="#two"]')!
                .getAttribute('aria-current')
        ).toBe('location')
        expect(
            document
                .querySelector('[href="#one"]')!
                .hasAttribute('aria-current')
        ).toBe(false)
    })

    it('falls back to the first entry before any heading is reached', () => {
        setup()
        document.getElementById('one')!.getBoundingClientRect = () =>
            ({ top: 500 }) as DOMRect
        initToc()

        expect(
            document
                .querySelector('[href="#one"]')!
                .getAttribute('aria-current')
        ).toBe('location')
    })

    it('marks the last heading at the bottom of the page, though it never reaches the line', () => {
        setup()
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 700 }) as DOMRect
        Object.defineProperty(document.documentElement, 'scrollHeight', {
            value: 800,
            configurable: true,
        })
        initToc()

        expect(
            document
                .querySelector('[href="#two"]')!
                .getAttribute('aria-current')
        ).toBe('location')
        expect(
            document
                .querySelector('[href="#one"]')!
                .hasAttribute('aria-current')
        ).toBe(false)
    })

    it('stops tracking an outline that left the page', () => {
        setup()
        const toc = document.querySelector('[data-toc]')!
        const oldHeading = document.getElementById('two')!
        initToc()
        // a new page arrives and its outline is bound too
        setup()
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 100 }) as DOMRect
        initToc()
        // the old heading now crosses the line, so a spy still tracking the old page would mark its link
        oldHeading.getBoundingClientRect = () => ({ top: 100 }) as DOMRect
        window.dispatchEvent(new Event('scroll'))

        expect(
            toc.querySelector('[href="#two"]')!.hasAttribute('aria-current')
        ).toBe(false)
        expect(
            document
                .querySelector('[href="#two"]')!
                .getAttribute('aria-current')
        ).toBe('location')
    })

    it('marks the clicked section of a sticky outline, though the next heading is above the 25% line', () => {
        document.body.innerHTML = `
        <nav data-toc data-toc-sticky>
          <a data-toc-link href="#one">One</a>
          <a data-toc-link href="#two">Two</a>
        </nav>
        <h2 id="one">One</h2><h2 id="two">Two</h2>`
        const nav = document.querySelector('[data-toc]')!
        nav.getBoundingClientRect = () => ({ bottom: 97 }) as DOMRect
        // the section a click just landed under the bar, and a short one that follows it inside the 25% line (200px)
        document.getElementById('one')!.getBoundingClientRect = () =>
            ({ top: 112 }) as DOMRect
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 190 }) as DOMRect
        initToc()

        expect(
            document
                .querySelector('[href="#one"]')!
                .getAttribute('aria-current')
        ).toBe('location')
        expect(
            document
                .querySelector('[href="#two"]')!
                .hasAttribute('aria-current')
        ).toBe(false)
    })

    it('marks the section the address names at the bottom of a page too short to scroll', () => {
        setup()
        document.getElementById('one')!.getBoundingClientRect = () =>
            ({ top: 100 }) as DOMRect
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 500 }) as DOMRect
        Object.defineProperty(document.documentElement, 'scrollHeight', {
            value: 800,
            configurable: true,
        })
        window.location.hash = '#one'
        initToc()

        expect(
            document
                .querySelector('[href="#one"]')!
                .getAttribute('aria-current')
        ).toBe('location')
        expect(
            document
                .querySelector('[href="#two"]')!
                .hasAttribute('aria-current')
        ).toBe(false)

        window.location.hash = ''
    })

    it('follows the address when it changes without a scroll', () => {
        setup()
        document.getElementById('one')!.getBoundingClientRect = () =>
            ({ top: 100 }) as DOMRect
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 500 }) as DOMRect
        Object.defineProperty(document.documentElement, 'scrollHeight', {
            value: 800,
            configurable: true,
        })
        initToc()
        window.location.hash = '#one'
        window.dispatchEvent(new HashChangeEvent('hashchange'))

        expect(
            document
                .querySelector('[href="#one"]')!
                .getAttribute('aria-current')
        ).toBe('location')

        window.location.hash = ''
    })

    it('follows a link click that pushes the address without a hashchange or a scroll', () => {
        setup()
        document.getElementById('one')!.getBoundingClientRect = () =>
            ({ top: 100 }) as DOMRect
        document.getElementById('two')!.getBoundingClientRect = () =>
            ({ top: 500 }) as DOMRect
        Object.defineProperty(document.documentElement, 'scrollHeight', {
            value: 800,
            configurable: true,
        })
        initToc()
        // at the bottom of a page that cannot scroll, the last section is current
        expect(
            document
                .querySelector('[href="#two"]')!
                .getAttribute('aria-current')
        ).toBe('location')

        // what the in-page link handler does: pushState, no hashchange, no scroll
        const one = document.querySelector<HTMLAnchorElement>('[href="#one"]')!
        one.addEventListener('click', (e) => {
            e.preventDefault()
            history.pushState(null, '', '#one')
        })
        one.click()

        expect(one.getAttribute('aria-current')).toBe('location')
        expect(
            document
                .querySelector('[href="#two"]')!
                .hasAttribute('aria-current')
        ).toBe(false)

        history.pushState(null, '', window.location.pathname)
    })

    it('finds a heading whose id has a literal percent sign', () => {
        document.body.innerHTML = `
        <nav data-toc>
          <a data-toc-link href="#intro">Intro</a>
          <a data-toc-link href="#100%-coverage">Coverage</a>
        </nav>
        <h2 id="intro">Intro</h2><h2 id="100%-coverage">100% coverage</h2>`
        const rect = (top: number) => ({ top }) as DOMRect
        document.getElementById('intro')!.getBoundingClientRect = () =>
            rect(-600)
        document.getElementById('100%-coverage')!.getBoundingClientRect = () =>
            rect(-100)

        expect(() => initToc()).not.toThrow()

        // The first link is the fallback when no heading is found, so the second being current proves the lookup worked.
        expect(
            document
                .querySelector('[href="#100%-coverage"]')!
                .getAttribute('aria-current')
        ).toBe('location')
        expect(
            document
                .querySelector('[href="#intro"]')!
                .hasAttribute('aria-current')
        ).toBe(false)
    })

    it('binds only the outlines a selector names, each once', () => {
        document.body.innerHTML = `
        <nav class="mine" data-toc><a data-toc-link href="#one">One</a></nav>
        <nav class="other" data-toc><a data-toc-link href="#one">One</a></nav>
        <nav class="third" data-toc><a data-toc-link href="#one">One</a></nav>
        <h2 id="one">One</h2>`
        document.getElementById('one')!.getBoundingClientRect = () =>
            ({ top: -300 }) as DOMRect

        initToc(document, '.mine, .other')

        const marked = (name: string) =>
            document.querySelector(`.${name} a`)!.hasAttribute('aria-current')
        expect([marked('mine'), marked('other'), marked('third')]).toEqual([
            true,
            true,
            false,
        ])

        // A selector list is matched as a whole, so a second call finds every outline already bound.
        const addListener = vi.spyOn(window, 'addEventListener')
        initToc(document, '.mine, .other')
        expect(addListener).not.toHaveBeenCalled()
        addListener.mockRestore()
    })

    it('moves the marker to the current entry and keeps it in view inside a long outline', () => {
        document.body.innerHTML = `
        <nav data-toc><ul class="toc__list">
          <li class="toc__item"><a data-toc-link href="#one">One</a></li>
          <li class="toc__item"><a data-toc-link href="#two">Two</a></li>
        </ul></nav>
        <h2 id="one">One</h2><h2 id="two">Two</h2>`
        const rect = (top: number) => ({ top }) as DOMRect
        document.getElementById('one')!.getBoundingClientRect = () => rect(-900)
        document.getElementById('two')!.getBoundingClientRect = () => rect(-50)
        const list = document.querySelector<HTMLElement>('.toc__list')!
        const items = document.querySelectorAll<HTMLElement>('.toc__item')
        const set = (el: Element, name: string, value: number) =>
            Object.defineProperty(el, name, { value, configurable: true })
        set(list, 'clientHeight', 100)
        set(list, 'scrollHeight', 400)
        set(items[1], 'offsetTop', 300)
        set(items[1], 'offsetHeight', 30)

        initToc()

        expect(list.style.getPropertyValue('--toc-y')).toBe('300px')
        expect(list.style.getPropertyValue('--toc-h')).toBe('30px')
        expect(list.scrollTop).toBe(230)
        expect(list.hasAttribute('data-more-above')).toBe(true)
        expect(list.hasAttribute('data-more-below')).toBe(true)
    })

    it('lets the reader scroll a long outline away from the current entry', () => {
        document.body.innerHTML = `
        <nav data-toc><ul class="toc__list">
          <li class="toc__item"><a data-toc-link href="#one">One</a></li>
          <li class="toc__item"><a data-toc-link href="#two">Two</a></li>
        </ul></nav>
        <h2 id="one">One</h2><h2 id="two">Two</h2>`
        const rect = (top: number) => ({ top }) as DOMRect
        document.getElementById('one')!.getBoundingClientRect = () => rect(-900)
        document.getElementById('two')!.getBoundingClientRect = () => rect(-50)
        const list = document.querySelector<HTMLElement>('.toc__list')!
        const items = document.querySelectorAll<HTMLElement>('.toc__item')
        const set = (el: Element, name: string, value: number) =>
            Object.defineProperty(el, name, { value, configurable: true })
        set(list, 'clientHeight', 100)
        set(list, 'scrollHeight', 400)
        set(items[1], 'offsetTop', 300)
        set(items[1], 'offsetHeight', 30)
        initToc()
        expect(list.scrollTop).toBe(230)

        list.scrollTop = 0
        list.dispatchEvent(new Event('scroll'))

        expect(list.scrollTop).toBe(0)
        expect(list.hasAttribute('data-more-above')).toBe(false)
        expect(list.hasAttribute('data-more-below')).toBe(true)
    })
})
