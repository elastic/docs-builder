import { initFlyoutResize, initFlyouts, initToasts } from './overlays'

describe('toast', () => {
    beforeEach(() => {
        document.body.innerHTML =
            '<div data-toast><p>Saved</p><button data-toast-dismiss hidden></button></div>'
        initToasts()
    })

    it('reveals the dismiss button and removes the toast when it is used', () => {
        const button = document.querySelector<HTMLButtonElement>(
            '[data-toast-dismiss]'
        )!
        expect(button.hidden).toBe(false)

        button.click()

        expect(document.querySelector('[data-toast]')).toBeNull()
    })
})

describe('flyout', () => {
    beforeEach(() => {
        document.body.innerHTML =
            '<button data-flyout-open="f" hidden>Open</button><dialog id="f"><p>x</p></dialog>'
        const dialog = document.getElementById('f') as HTMLDialogElement
        dialog.show = vi.fn(function (this: HTMLDialogElement) {
            this.setAttribute('open', '')
        })
        dialog.showModal = vi.fn()
        dialog.close = vi.fn(function (this: HTMLDialogElement) {
            this.removeAttribute('open')
            this.dispatchEvent(new Event('close'))
        })
        initFlyouts()
    })

    it('reveals the trigger and docks the panel without a modal', () => {
        const trigger =
            document.querySelector<HTMLButtonElement>('[data-flyout-open]')!
        expect(trigger.hidden).toBe(false)

        trigger.click()

        const dialog = document.getElementById('f') as HTMLDialogElement
        expect(dialog.show).toHaveBeenCalled()
        expect(dialog.showModal).not.toHaveBeenCalled()
    })

    it('stays open for a click on itself or on the page', () => {
        const dialog = document.getElementById('f') as HTMLDialogElement
        document.querySelector<HTMLButtonElement>('[data-flyout-open]')!.click()

        dialog.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        document.body.dispatchEvent(new MouseEvent('click', { bubbles: true }))

        expect(dialog.close).not.toHaveBeenCalled()
    })

    it('closes on Escape from inside and returns focus to the trigger', () => {
        const dialog = document.getElementById('f') as HTMLDialogElement
        const trigger =
            document.querySelector<HTMLButtonElement>('[data-flyout-open]')!
        trigger.click()

        dialog
            .querySelector('p')!
            .dispatchEvent(
                new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })
            )

        expect(dialog.hasAttribute('open')).toBe(false)
        expect(document.activeElement).toBe(trigger)
    })

    it('leaves focus where the reader put it outside after a close', () => {
        const dialog = document.getElementById('f') as HTMLDialogElement
        document.querySelector<HTMLButtonElement>('[data-flyout-open]')!.click()
        const elsewhere = document.createElement('input')
        document.body.append(elsewhere)
        elsewhere.focus()

        dialog.close()

        expect(document.activeElement).toBe(elsewhere)
    })

    it('leaves a trigger hidden when its dialog is missing', () => {
        document.body.innerHTML =
            '<button data-flyout-open="nope" hidden></button>'
        initFlyouts()

        expect(
            document.querySelector<HTMLButtonElement>('button')!.hidden
        ).toBe(true)
    })
})

describe('flyout resize', () => {
    beforeEach(() => {
        localStorage.clear()
        document.body.innerHTML = `<dialog data-flyout-resizable><div data-flyout-handle hidden tabindex="0"></div></dialog>`
    })

    it('reveals the handle and resizes with the arrow keys', () => {
        initFlyoutResize()
        const dialog = document.querySelector<HTMLElement>('dialog')!
        const handle = document.querySelector<HTMLElement>(
            '[data-flyout-handle]'
        )!
        dialog.getBoundingClientRect = () => ({ width: 400 }) as DOMRect

        handle.dispatchEvent(
            new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true })
        )

        expect(handle.hidden).toBe(false)
        expect(dialog.style.getPropertyValue('--flyout-width')).toBe('424px')
        expect(localStorage.getItem('docs-flyout-width')).toBe('424')
    })

    it('restores the saved width and never goes below the minimum', () => {
        localStorage.setItem('docs-flyout-width', '100')
        initFlyoutResize()

        expect(
            document
                .querySelector<HTMLElement>('dialog')!
                .style.getPropertyValue('--flyout-width')
        ).toBe('320px')
    })

    it('still resizes when browser storage is blocked', () => {
        const blocked = () => {
            throw new DOMException('blocked', 'SecurityError')
        }
        const get = vi
            .spyOn(Storage.prototype, 'getItem')
            .mockImplementation(blocked)
        const set = vi
            .spyOn(Storage.prototype, 'setItem')
            .mockImplementation(blocked)
        try {
            expect(() => initFlyoutResize()).not.toThrow()
            const dialog = document.querySelector<HTMLElement>('dialog')!
            dialog.getBoundingClientRect = () => ({ width: 400 }) as DOMRect
            document
                .querySelector<HTMLElement>('[data-flyout-handle]')!
                .dispatchEvent(
                    new KeyboardEvent('keydown', {
                        key: 'ArrowLeft',
                        bubbles: true,
                    })
                )

            expect(dialog.style.getPropertyValue('--flyout-width')).toBe(
                '424px'
            )
        } finally {
            get.mockRestore()
            set.mockRestore()
        }
    })
})
