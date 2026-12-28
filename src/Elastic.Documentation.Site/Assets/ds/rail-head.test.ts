import { bindRailHeads } from './rail-head'
import { beforeEach, describe, expect, it, vi } from 'vitest'

const markup = `
<div class="rail-head">
  <button type="button" data-rail-trigger popovertarget="menu">9.0</button>
  <div id="menu" data-rail-menu>
    <a href="/9">9.0</a>
    <a href="/8" aria-current="true">8.19</a>
    <a href="/7">7.17</a>
  </div>
</div>`

const press = (target: Element, key: string) =>
    target.dispatchEvent(
        new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true })
    )

describe('rail head keyboard', () => {
    beforeEach(() => {
        document.body.innerHTML = markup
        bindRailHeads()
    })

    const links = () =>
        Array.from(document.querySelectorAll<HTMLAnchorElement>('#menu a'))

    it('opens the menu with Down on the button and lands on the current choice once placed', () => {
        const menu = document.getElementById('menu')!
        menu.showPopover = vi.fn()
        const trigger = document.querySelector('[data-rail-trigger]')!

        expect(press(trigger, 'ArrowDown')).toBe(false)
        expect(menu.showPopover).toHaveBeenCalledOnce()
        menu.dispatchEvent(new Event('floating:placed'))

        expect(document.activeElement).toBe(links()[1])
    })

    it('moves between links with the arrows and wraps', () => {
        links()[2].focus()
        press(links()[2], 'ArrowDown')
        expect(document.activeElement).toBe(links()[0])

        press(links()[0], 'ArrowUp')
        expect(document.activeElement).toBe(links()[2])
    })

    it('jumps to the ends with Home and End', () => {
        links()[1].focus()
        press(links()[1], 'End')
        expect(document.activeElement).toBe(links()[2])

        press(links()[2], 'Home')
        expect(document.activeElement).toBe(links()[0])
    })

    it('leaves other keys alone so Escape and Tab keep their native behaviour', () => {
        links()[0].focus()

        expect(press(links()[0], 'Escape')).toBe(true)
        expect(press(links()[0], 'Tab')).toBe(true)
    })
})
