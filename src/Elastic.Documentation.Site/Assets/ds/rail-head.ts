// Keyboard use of the rail head's menu. The menu itself is a popover opened by its button, so click, Enter, Space, Escape and
// clicking away already work without script. This adds the arrow keys: Down on the button opens the menu and lands on the current
// choice, and the arrows, Home and End move between its links. Hooks are data attributes, never styling classes.
const TRIGGER = '[data-rail-trigger]'
const MENU = '[data-rail-menu]'

function itemsOf(menu: HTMLElement): HTMLAnchorElement[] {
    return Array.from(
        menu.querySelectorAll<HTMLAnchorElement>('a[href]')
    ).filter((a) => !a.closest('details:not([open])'))
}

function isOpen(menu: HTMLElement): boolean {
    try {
        return menu.matches(':popover-open')
    } catch {
        return false
    }
}

// The link to start on: the one that is the current choice, or else the first.
function entryPoint(menu: HTMLElement): HTMLAnchorElement | undefined {
    const items = itemsOf(menu)
    return (
        items.find((a) => a.getAttribute('aria-current') === 'true') ?? items[0]
    )
}

function open(trigger: HTMLElement, menu: HTMLElement) {
    if (isOpen(menu)) {
        entryPoint(menu)?.focus()
        return
    }
    // A menu that floating.ts has not placed yet is invisible, so it cannot take focus until then.
    menu.addEventListener('floating:placed', () => entryPoint(menu)?.focus(), {
        once: true,
    })
    menu.showPopover()
    trigger.setAttribute('aria-expanded', 'true')
}

function onTriggerKey(event: KeyboardEvent, trigger: HTMLElement) {
    if (event.key !== 'ArrowDown') return
    const menu = document.getElementById(
        trigger.getAttribute('popovertarget') ?? ''
    )
    if (!menu) return
    event.preventDefault()
    open(trigger, menu)
}

function onMenuKey(event: KeyboardEvent, menu: HTMLElement) {
    const items = itemsOf(menu)
    if (items.length === 0) return
    const at = items.indexOf(document.activeElement as HTMLAnchorElement)
    let next: number
    switch (event.key) {
        case 'ArrowDown':
            next = (at + 1) % items.length
            break
        case 'ArrowUp':
            next = (at <= 0 ? items.length : at) - 1
            break
        case 'Home':
            next = 0
            break
        case 'End':
            next = items.length - 1
            break
        default:
            return
    }
    event.preventDefault()
    items[next].focus()
}

let bound = false

/** Delegated on the document, so it survives page swaps; calling it again does nothing. */
export function bindRailHeads() {
    if (bound) return
    bound = true
    document.addEventListener('keydown', (event) => {
        const target = event.target
        if (!(target instanceof Element)) return
        const trigger = target.closest<HTMLElement>(TRIGGER)
        if (trigger) return onTriggerKey(event, trigger)
        const menu = target.closest<HTMLElement>(MENU)
        if (menu) onMenuKey(event, menu)
    })
}
