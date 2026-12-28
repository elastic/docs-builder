// A docked panel is a non-modal <dialog> (Ask AI, a flyout). show() leaves the page behind it interactive, with no scrim and no focus
// trap. A modal dialog closes on Escape by itself and a non-modal one does not, so this closes it on Escape while focus is inside it
// and puts focus back on the control that opened it, however it closed (Escape, its close button, or script).

const openers = new WeakMap<HTMLDialogElement, HTMLElement>()
const bound = new WeakSet<HTMLDialogElement>()

function bind(dialog: HTMLDialogElement) {
    if (bound.has(dialog)) return
    bound.add(dialog)
    dialog.addEventListener('keydown', (event) => {
        if (event.key !== 'Escape' || event.isComposing) return
        event.preventDefault()
        dialog.close()
    })
    dialog.addEventListener('close', () => {
        const opener = openers.get(dialog)
        openers.delete(dialog)
        // Focus stays where the reader put it when it is already outside the panel (they clicked on the page).
        const active = document.activeElement
        const outside =
            active !== null &&
            active !== document.body &&
            !dialog.contains(active)
        if (opener?.isConnected && !outside) opener.focus()
    })
}

export function openDocked(
    dialog: HTMLDialogElement,
    opener: HTMLElement | null,
    focus?: HTMLElement | null
) {
    bind(dialog)
    if (opener) openers.set(dialog, opener)
    if (!dialog.open) dialog.show()
    focus?.focus()
}
