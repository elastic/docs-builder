// The applies-to badge opens its panel as a popover, and floating.ts places it beside the button.
// A page renders the badge many times, from Markdown, tables and API pages that share no counter, so the server cannot give each
// panel or button a unique id. Binding gives them ids, points the button at the panel and makes the panel a manual popover.
// Unbound (no script, or no Popover API) the panel shows while the button has focus.
// Hooks: [data-applies-popover] on the wrapper, [data-applies-trigger] on the button and [data-applies-panel] on the panel.
//
// How it opens: a mouse resting on the badge opens it after OPEN_DELAY_MS and leaving closes it after CLOSE_DELAY_MS, and the
// panel stays open while the mouse is over it. Focus opens it at once. A click or Enter pins it open, and a second one closes
// it; a tap does the same, since a touch screen has no hover. Escape, a press outside, the badge scrolling out of view or a
// `<details>` around it collapsing all close it. The popover is `manual`, so opening a badge never closes an unrelated menu.
export const OPEN_DELAY_MS = 250
export const CLOSE_DELAY_MS = 150

const ROOT = '[data-applies-popover]'
const TRIGGER = '[data-applies-trigger]'
const PANEL = '[data-applies-panel]'
const ITEM = '.applies-popover__item'
const ITEM_NAME = '.applies-popover__item-name'
const ITEM_DESCRIPTION = '.applies-popover__item-description'
// A theme opts in to folding an inline item's description by setting this custom property to 1 on the panel. The inline form is
// phrasing content, so it cannot hold the `<details>` the block form folds with; the descriptions stay in the HTML and script folds them.
const COLLAPSIBLE = '--applies-collapsible'

type State = {
    open: boolean
    pinned: boolean
    hovered: boolean
    openTimer?: number
    closeTimer?: number
    release?: () => void
}

const states = new WeakMap<HTMLElement, State>()
const openRoots = new Set<HTMLElement>()
let count = 0
let listening = false

const stateOf = (root: HTMLElement): State => {
    let state = states.get(root)
    if (!state) {
        state = { open: false, pinned: false, hovered: false }
        states.set(root, state)
    }
    return state
}

const triggerOf = (root: HTMLElement) =>
    root.querySelector<HTMLElement>(TRIGGER)
const panelOf = (root: HTMLElement) => root.querySelector<HTMLElement>(PANEL)

/** The bound badge `target` is in, or null. */
function rootAt(target: EventTarget | null): HTMLElement | null {
    if (!(target instanceof Element)) return null
    const root = target.closest<HTMLElement>(ROOT)
    return root?.hasAttribute('data-applies-bound') ? root : null
}

function clearTimers(state: State) {
    window.clearTimeout(state.openTimer)
    window.clearTimeout(state.closeTimer)
}

/** While a badge is open: close it when it scrolls out of view or a `<details>` around it collapses. */
function watch(root: HTMLElement, trigger: HTMLElement): () => void {
    const releases: Array<() => void> = []
    if (typeof IntersectionObserver === 'function') {
        const observer = new IntersectionObserver((entries) => {
            if (entries.some((entry) => !entry.isIntersecting)) close(root)
        })
        observer.observe(trigger)
        releases.push(() => observer.disconnect())
    }
    for (
        let details = root.parentElement?.closest('details');
        details;
        details = details.parentElement?.closest('details')
    ) {
        const el = details
        const onToggle = () => {
            if (!el.open) close(root)
        }
        el.addEventListener('toggle', onToggle)
        releases.push(() => el.removeEventListener('toggle', onToggle))
    }
    return () => releases.forEach((release) => release())
}

function open(root: HTMLElement) {
    const state = stateOf(root)
    window.clearTimeout(state.closeTimer)
    window.clearTimeout(state.openTimer)
    if (state.open) return
    const panel = panelOf(root)
    const trigger = triggerOf(root)
    if (!panel?.isConnected || !trigger) return
    state.open = true
    openRoots.add(root)
    trigger.setAttribute('aria-expanded', 'true')
    panel.showPopover()
    state.release = watch(root, trigger)
}

/** Forgets that the badge is open. Whoever hid the panel, this keeps the state in step with it. */
function settle(root: HTMLElement) {
    const state = stateOf(root)
    clearTimers(state)
    state.pinned = false
    if (!state.open) return false
    state.open = false
    openRoots.delete(root)
    state.release?.()
    state.release = undefined
    triggerOf(root)?.setAttribute('aria-expanded', 'false')
    return true
}

function close(root: HTMLElement) {
    if (!settle(root)) return
    const panel = panelOf(root)
    if (panel?.isConnected) panel.hidePopover()
}

/** A page swap, or the browser, can hide the panel without asking us. */
function onToggle(event: Event) {
    const panel = event.target
    if (!(panel instanceof HTMLElement) || !panel.matches(PANEL)) return
    if ((event as ToggleEvent).newState !== 'closed') return
    const root = rootAt(panel)
    if (root) settle(root)
}

function scheduleOpen(root: HTMLElement) {
    const state = stateOf(root)
    window.clearTimeout(state.closeTimer)
    if (state.open) return
    window.clearTimeout(state.openTimer)
    state.openTimer = window.setTimeout(() => open(root), OPEN_DELAY_MS)
}

function scheduleClose(root: HTMLElement) {
    const state = stateOf(root)
    window.clearTimeout(state.openTimer)
    if (!state.open || state.pinned) return
    window.clearTimeout(state.closeTimer)
    state.closeTimer = window.setTimeout(() => close(root), CLOSE_DELAY_MS)
}

/** Whether keyboard focus sits on the badge or in its panel. */
const hasFocus = (root: HTMLElement) =>
    root.contains(document.activeElement) &&
    document.activeElement !== document.body

function onPointerOver(event: PointerEvent) {
    if (event.pointerType !== 'mouse') return
    const root = rootAt(event.target)
    if (!root || rootAt(event.relatedTarget) === root) return
    stateOf(root).hovered = true
    scheduleOpen(root)
}

function onPointerOut(event: PointerEvent) {
    if (event.pointerType !== 'mouse') return
    const root = rootAt(event.target)
    if (!root || rootAt(event.relatedTarget) === root) return
    stateOf(root).hovered = false
    // A badge the reader tabbed to stays open until focus leaves it.
    if (hasFocus(root)) return
    scheduleClose(root)
}

function onFocusIn(event: FocusEvent) {
    const root = rootAt(event.target)
    if (root && event.target === triggerOf(root)) open(root)
}

function onFocusOut(event: FocusEvent) {
    const root = rootAt(event.target)
    if (!root || root.contains(event.relatedTarget as Node | null)) return
    const state = stateOf(root)
    // A press inside the panel moves focus to nowhere for a moment; the pointer or the pin says the reader is still there.
    if (!event.relatedTarget && (state.pinned || state.hovered)) return
    close(root)
}

/** A click or Enter pins the badge open, and a second one closes it. The button's own `popovertarget` toggle is cancelled. */
function onClick(event: MouseEvent) {
    if (!(event.target instanceof Element)) return
    const name = foldingName(event.target)
    if (name) {
        toggleItem(name)
        return
    }
    const trigger = event.target.closest<HTMLElement>(TRIGGER)
    const root = trigger ? rootAt(trigger) : null
    if (!root) return
    event.preventDefault()
    const state = stateOf(root)
    if (state.pinned) {
        close(root)
        return
    }
    open(root)
    state.pinned = true
}

/** Gives each inline item that has a description a name that folds it. */
function makeItemsCollapsible(panel: HTMLElement) {
    if (getComputedStyle(panel).getPropertyValue(COLLAPSIBLE).trim() !== '1')
        return
    panel.querySelectorAll<HTMLElement>(ITEM).forEach((item) => {
        const name = item.querySelector<HTMLElement>(`:scope > ${ITEM_NAME}`)
        if (!name || !item.querySelector(`:scope > ${ITEM_DESCRIPTION}`)) return
        name.setAttribute('role', 'button')
        name.tabIndex = 0
        name.setAttribute('aria-expanded', 'false')
        item.setAttribute('data-collapsed', '')
    })
}

function toggleItem(name: HTMLElement) {
    const item = name.closest<HTMLElement>(ITEM)
    if (!item) return
    const collapsed = item.hasAttribute('data-collapsed')
    item.toggleAttribute('data-collapsed', !collapsed)
    name.setAttribute('aria-expanded', String(collapsed))
}

const foldingName = (target: EventTarget | null) =>
    target instanceof Element
        ? target.closest<HTMLElement>(`${ITEM_NAME}[role="button"]`)
        : null

function onKeyDown(event: KeyboardEvent) {
    const name = foldingName(event.target)
    if (name && (event.key === 'Enter' || event.key === ' ')) {
        event.preventDefault()
        toggleItem(name)
        return
    }
    if (event.key !== 'Escape' || openRoots.size === 0) return
    // Escape closes the topmost thing: the badge first, then whatever it sits in.
    event.stopPropagation()
    for (const root of [...openRoots]) {
        if (hasFocus(root)) triggerOf(root)?.focus()
        close(root)
    }
}

function onPointerDown(event: PointerEvent) {
    for (const root of [...openRoots])
        if (!root.contains(event.target as Node | null)) close(root)
}

function listen() {
    if (listening) return
    listening = true
    document.addEventListener('pointerover', onPointerOver)
    document.addEventListener('pointerout', onPointerOut)
    document.addEventListener('toggle', onToggle, true)
    document.addEventListener('focusin', onFocusIn)
    document.addEventListener('focusout', onFocusOut)
    // Capture, so the button's native toggle never runs, and so a swap or a handler higher up cannot swallow the key first.
    document.addEventListener('click', onClick, true)
    document.addEventListener('keydown', onKeyDown, true)
    document.addEventListener('pointerdown', onPointerDown, true)
}

export function initAppliesPopovers(scope: ParentNode = document) {
    if (typeof HTMLElement.prototype.showPopover !== 'function') return
    listen()
    scope
        .querySelectorAll<HTMLElement>(`${ROOT}:not([data-applies-bound])`)
        .forEach((root) => {
            const trigger = triggerOf(root)
            const panel = panelOf(root)
            if (!trigger || !panel) return
            const n = ++count
            panel.id = `applies-popover-${n}`
            trigger.id = trigger.id || `applies-trigger-${n}`
            // A disclosure: the button says whether the panel is open, and the panel is named by the badge that opens it.
            panel.setAttribute('popover', 'manual')
            panel.setAttribute('role', 'group')
            panel.setAttribute('aria-labelledby', trigger.id)
            // Focusable, so a press inside it keeps focus in the badge and does not read as leaving it.
            panel.tabIndex = -1
            makeItemsCollapsible(panel)
            trigger.setAttribute('popovertarget', panel.id)
            trigger.setAttribute('aria-controls', panel.id)
            trigger.setAttribute('aria-expanded', 'false')
            root.dataset.appliesBound = ''
        })
}

/** A cloned badge carries the original's panel id and `popovertarget`, so it would open the original panel. Unbind it, then `initAppliesPopovers` binds the copy. */
export function unbindAppliesPopovers(scope: ParentNode) {
    scope
        .querySelectorAll<HTMLElement>('[data-applies-bound]')
        .forEach((root) => {
            const trigger = triggerOf(root)
            const panel = panelOf(root)
            for (const name of [
                'id',
                'popover',
                'role',
                'aria-labelledby',
                'tabindex',
            ])
                panel?.removeAttribute(name)
            // The copy's panel starts closed, whatever state the original was in.
            for (const name of [
                'popovertarget',
                'aria-controls',
                'aria-expanded',
            ])
                trigger?.removeAttribute(name)
            if (trigger?.id.startsWith('applies-trigger-'))
                trigger.removeAttribute('id')
            delete root.dataset.appliesBound
        })
}
