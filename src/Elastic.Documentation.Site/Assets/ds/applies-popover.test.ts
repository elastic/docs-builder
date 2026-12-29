import {
    CLOSE_DELAY_MS,
    initAppliesPopovers,
    OPEN_DELAY_MS,
    unbindAppliesPopovers,
} from './applies-popover'

const badge = `
<span class="applies-popover" data-applies-popover>
  <button type="button" data-applies-trigger>Stack 9.1+</button>
  <span data-applies-panel>Details</span>
</span>`

describe('applies-to popovers', () => {
    const showPopover = HTMLElement.prototype.showPopover
    const hidePopover = HTMLElement.prototype.hidePopover

    beforeEach(() => {
        // jsdom has no popover API; the module binds only where it exists. The stand-ins mark the panel open and fire the
        // `toggle` event the browser would.
        HTMLElement.prototype.showPopover = vi.fn(function (this: HTMLElement) {
            this.dataset.testOpen = ''
        })
        HTMLElement.prototype.hidePopover = vi.fn(function (this: HTMLElement) {
            delete this.dataset.testOpen
        })
        document.body.innerHTML = badge + badge
    })

    afterEach(() => {
        vi.useRealTimers()
        HTMLElement.prototype.showPopover = showPopover
        HTMLElement.prototype.hidePopover = hidePopover
    })

    const triggers = () =>
        Array.from(
            document.querySelectorAll<HTMLElement>('[data-applies-trigger]')
        )
    const panels = () =>
        Array.from(document.querySelectorAll('[data-applies-panel]'))

    it('makes each button open its own panel as a popover', () => {
        initAppliesPopovers()

        const [first, second] = panels()
        expect(first.getAttribute('popover')).toBe('manual')
        expect(first.id).not.toBe(second.id)
        triggers().forEach((trigger, i) =>
            expect(trigger.getAttribute('popovertarget')).toBe(panels()[i].id)
        )
    })

    it('gives badges brought in by a later swap ids of their own', () => {
        initAppliesPopovers()
        const before = panels().map((panel) => panel.id)

        document.body.insertAdjacentHTML('beforeend', badge)
        initAppliesPopovers()

        const added = panels()[2]
        expect(before).not.toContain(added.id)
        expect(
            panels()
                .slice(0, 2)
                .map((panel) => panel.id)
        ).toEqual(before)
    })

    it('leaves the panel to show on focus where the browser has no popovers', () => {
        HTMLElement.prototype.showPopover =
            undefined as unknown as typeof showPopover

        initAppliesPopovers()

        expect(panels()[0].hasAttribute('popover')).toBe(false)
        expect(
            document
                .querySelector('[data-applies-popover]')!
                .hasAttribute('data-applies-bound')
        ).toBe(false)
    })

    it('gives a cloned badge a panel of its own once it is unbound', () => {
        document.body.innerHTML = badge
        initAppliesPopovers()
        const original = panels()[0]
        triggers()[0].setAttribute('aria-expanded', 'true')
        const copy = document.createElement('div')
        copy.innerHTML = document.body.innerHTML

        unbindAppliesPopovers(copy)
        document.body.append(copy)
        initAppliesPopovers(copy)

        const copied = copy.querySelector('[data-applies-panel]')!
        expect(copied.id).not.toBe(original.id)
        expect(
            copy
                .querySelector('[data-applies-trigger]')!
                .getAttribute('popovertarget')
        ).toBe(copied.id)
        // The copy starts closed, whatever state the original was in.
        expect(
            copy
                .querySelector('[data-applies-trigger]')!
                .getAttribute('aria-expanded')
        ).toBe('false')
    })
    describe('behaviour', () => {
        const isOpen = (i = 0) => panels()[i].hasAttribute('data-test-open')
        const mouse = (type: string, target: Element, related?: Element) =>
            target.dispatchEvent(
                Object.assign(
                    new MouseEvent(type, {
                        bubbles: true,
                        relatedTarget: related ?? null,
                    }),
                    { pointerType: 'mouse' }
                )
            )
        const key = (key: string, target: Element = document.body) =>
            target.dispatchEvent(
                new KeyboardEvent('keydown', { key, bubbles: true })
            )
        const hover = (i = 0) => mouse('pointerover', triggers()[i])
        const unhover = (i = 0) =>
            mouse('pointerout', triggers()[i], document.body)

        beforeEach(() => {
            vi.useFakeTimers()
            initAppliesPopovers()
        })

        it('describes the disclosure for assistive technology', () => {
            const [trigger] = triggers()
            const [panel] = panels()
            expect(trigger.getAttribute('aria-controls')).toBe(panel.id)
            expect(trigger.getAttribute('aria-expanded')).toBe('false')
            expect(panel.getAttribute('popover')).toBe('manual')
            expect(panel.getAttribute('aria-labelledby')).toBe(trigger.id)
        })

        it('opens on hover only after the open delay', () => {
            hover()

            vi.advanceTimersByTime(OPEN_DELAY_MS - 1)
            expect(isOpen()).toBe(false)
            vi.advanceTimersByTime(1)
            expect(isOpen()).toBe(true)
            expect(triggers()[0].getAttribute('aria-expanded')).toBe('true')
        })

        it('does not open when the mouse passes over without resting', () => {
            hover()
            vi.advanceTimersByTime(OPEN_DELAY_MS - 50)
            unhover()
            vi.advanceTimersByTime(OPEN_DELAY_MS)

            expect(isOpen()).toBe(false)
        })

        it('ignores touch and pen hover: a tap is the way in', () => {
            triggers()[0].dispatchEvent(
                Object.assign(
                    new MouseEvent('pointerover', { bubbles: true }),
                    {
                        pointerType: 'touch',
                    }
                )
            )
            vi.advanceTimersByTime(OPEN_DELAY_MS * 2)

            expect(isOpen()).toBe(false)
        })

        it('closes after the close delay once the mouse leaves', () => {
            hover()
            vi.advanceTimersByTime(OPEN_DELAY_MS)
            unhover()

            vi.advanceTimersByTime(CLOSE_DELAY_MS - 1)
            expect(isOpen()).toBe(true)
            vi.advanceTimersByTime(1)
            expect(isOpen()).toBe(false)
        })

        it('stays open while the mouse is on the panel', () => {
            hover()
            vi.advanceTimersByTime(OPEN_DELAY_MS)
            // The pointer crosses from the button to the panel, then rests there.
            mouse('pointerout', triggers()[0], panels()[0])
            mouse('pointerover', panels()[0], triggers()[0])
            vi.advanceTimersByTime(CLOSE_DELAY_MS * 4)

            expect(isOpen()).toBe(true)
        })

        it('opens on focus at once and closes when focus leaves', () => {
            triggers()[0].focus()
            expect(isOpen()).toBe(true)

            triggers()[1].focus()
            expect(isOpen(0)).toBe(false)
            expect(isOpen(1)).toBe(true)
        })

        it('keeps a focus-opened badge open when the mouse passes over it and away', () => {
            triggers()[0].focus()
            hover()
            unhover()
            vi.advanceTimersByTime(CLOSE_DELAY_MS * 4)

            expect(isOpen()).toBe(true)
        })

        it('pins the badge open on click and unpins on the next one', () => {
            hover()
            vi.advanceTimersByTime(OPEN_DELAY_MS)

            triggers()[0].click()
            unhover()
            vi.advanceTimersByTime(CLOSE_DELAY_MS * 4)
            expect(isOpen()).toBe(true)

            triggers()[0].click()
            expect(isOpen()).toBe(false)
        })

        it('cancels the click so the button does not also toggle the popover', () => {
            const click = new MouseEvent('click', {
                bubbles: true,
                cancelable: true,
            })
            triggers()[0].dispatchEvent(click)

            expect(click.defaultPrevented).toBe(true)
        })

        it('pins on a tap, which has no hover, and a second tap closes it', () => {
            triggers()[0].click()
            expect(isOpen()).toBe(true)

            triggers()[0].click()
            expect(isOpen()).toBe(false)
        })

        it('closes on Escape, pinned or not, and keeps focus on the button', () => {
            triggers()[0].focus()
            triggers()[0].click()

            key('Escape', triggers()[0])

            expect(isOpen()).toBe(false)
            expect(document.activeElement).toBe(triggers()[0])
            expect(triggers()[0].getAttribute('aria-expanded')).toBe('false')
        })

        it('closes on Escape when only the mouse opened it', () => {
            hover()
            vi.advanceTimersByTime(OPEN_DELAY_MS)

            key('Escape')

            expect(isOpen()).toBe(false)
        })

        it('does not swallow other keys or an Escape with nothing open', () => {
            const seen = vi.fn()
            document.body.addEventListener('keydown', seen)

            key('Escape')
            key('Enter')

            expect(seen).toHaveBeenCalledTimes(2)
            document.body.removeEventListener('keydown', seen)
        })

        it('closes on a press outside but not on a press inside', () => {
            triggers()[0].click()

            panels()[0].dispatchEvent(
                new MouseEvent('pointerdown', { bubbles: true })
            )
            expect(isOpen()).toBe(true)

            document.body.dispatchEvent(
                new MouseEvent('pointerdown', { bubbles: true })
            )
            expect(isOpen()).toBe(false)
        })

        it('closes when the badge scrolls out of view', () => {
            let callback: IntersectionObserverCallback = () => {}
            const observe = vi.fn()
            vi.stubGlobal(
                'IntersectionObserver',
                class {
                    constructor(cb: IntersectionObserverCallback) {
                        callback = cb
                    }
                    observe = observe
                    disconnect() {}
                }
            )
            triggers()[0].click()
            expect(observe).toHaveBeenCalledWith(triggers()[0])

            callback(
                [{ isIntersecting: true } as IntersectionObserverEntry],
                {} as IntersectionObserver
            )
            expect(isOpen()).toBe(true)
            callback(
                [{ isIntersecting: false } as IntersectionObserverEntry],
                {} as IntersectionObserver
            )

            expect(isOpen()).toBe(false)
            vi.unstubAllGlobals()
        })

        it('closes when a details around it collapses', () => {
            document.body.innerHTML = `<details open>${badge}</details>`
            initAppliesPopovers()
            const details = document.querySelector('details')!
            triggers()[0].click()
            expect(isOpen()).toBe(true)

            details.open = false
            details.dispatchEvent(new Event('toggle'))

            expect(isOpen()).toBe(false)
        })

        it('follows the panel when the browser hides it', () => {
            triggers()[0].click()
            const toggle = new Event('toggle')
            Object.assign(toggle, { newState: 'closed' })
            panels()[0].dispatchEvent(toggle)

            expect(triggers()[0].getAttribute('aria-expanded')).toBe('false')
            // Pinned state went with it: a click opens again instead of closing.
            triggers()[0].click()
            expect(isOpen()).toBe(true)
        })
    })

    describe('folding an inline item', () => {
        const inline = `
<span class="applies-popover applies-popover--inline" data-applies-popover>
  <button type="button" data-applies-trigger>Stack 9.1+</button>
  <span data-applies-panel>
    <span class="applies-popover__item">
      <span class="applies-popover__item-name">Generally available</span>
      <span class="applies-popover__item-description">Ready for production.</span>
    </span>
    <span class="applies-popover__item">
      <span class="applies-popover__item-name">No description</span>
    </span>
  </span>
</span>`
        const item = () =>
            document.querySelector<HTMLElement>('.applies-popover__item')!
        const name = () =>
            item().querySelector<HTMLElement>('.applies-popover__item-name')!

        const render = (collapsible: boolean) => {
            document.body.innerHTML = inline
            if (collapsible)
                document
                    .querySelector<HTMLElement>('[data-applies-panel]')!
                    .style.setProperty('--applies-collapsible', '1')
            initAppliesPopovers()
        }

        it('does nothing unless the theme opts in', () => {
            render(false)

            expect(name().hasAttribute('role')).toBe(false)
            expect(item().hasAttribute('data-collapsed')).toBe(false)
        })

        it('starts folded and toggles on a click', () => {
            render(true)

            expect(name().getAttribute('role')).toBe('button')
            expect(name().tabIndex).toBe(0)
            expect(item().hasAttribute('data-collapsed')).toBe(true)
            expect(name().getAttribute('aria-expanded')).toBe('false')

            name().click()
            expect(item().hasAttribute('data-collapsed')).toBe(false)
            expect(name().getAttribute('aria-expanded')).toBe('true')

            name().click()
            expect(item().hasAttribute('data-collapsed')).toBe(true)
        })

        it('toggles from the keyboard', () => {
            render(true)

            name().dispatchEvent(
                new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })
            )
            expect(item().hasAttribute('data-collapsed')).toBe(false)
        })

        it('leaves an item with no description as plain text', () => {
            render(true)
            const plain = document.querySelectorAll<HTMLElement>(
                '.applies-popover__item-name'
            )[1]

            expect(plain.hasAttribute('role')).toBe(false)
        })
    })
})
