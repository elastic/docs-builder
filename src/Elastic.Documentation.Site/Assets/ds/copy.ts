// Adds copy-to-clipboard to code blocks. The button is rendered hidden and revealed here because it cannot work without JavaScript.
// Hooks are data attributes: [data-copy] on the button inside the block that holds the code.
const resetAfterMs = 2000

function codeText(block: Element): string {
    const clone = block.cloneNode(true) as Element
    // Callout markers are decoration, never part of the code.
    clone
        .querySelectorAll('.code-callout, [data-copy], figcaption')
        .forEach((node) => node.remove())
    return Array.from(clone.querySelectorAll('pre code'))
        .map((code) => code.textContent ?? '')
        .join('\n')
        .replace(/\n+$/, '')
}

export function initCopyButtons(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLButtonElement>(
            '[data-copy]:not([data-copy-bound])'
        )
        .forEach((button) => {
            const block = button.closest('figure, [data-code-block]')
            if (!block || !navigator.clipboard) return

            button.dataset.copyBound = ''
            button.hidden = false
            // The button stays in its copied state while the pointer or focus is on it, and goes back a moment after both leave.
            let timer: number | undefined
            let engaged = false
            const settle = () => {
                window.clearTimeout(timer)
                if (engaged) return
                timer = window.setTimeout(
                    () => delete button.dataset.copied,
                    resetAfterMs
                )
            }
            const engage = (on: boolean) => {
                engaged = on
                if (button.dataset.copied !== undefined) settle()
            }
            button.addEventListener('mouseenter', () => engage(true))
            button.addEventListener('mouseleave', () => engage(false))
            button.addEventListener('focus', () => engage(true))
            button.addEventListener('blur', () => engage(false))
            button.addEventListener('click', async () => {
                try {
                    await navigator.clipboard.writeText(codeText(block))
                } catch {
                    return
                }
                button.dataset.copied = ''
                settle()
            })
        })
}

// Buttons that copy a fixed string, such as an install command: [data-copy-text] holds the text.
export function initCopyText(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLButtonElement>(
            'button[data-copy-text]:not([data-copy-text-bound])'
        )
        .forEach((button) => {
            if (!navigator.clipboard) return
            button.dataset.copyTextBound = ''
            button.hidden = false
            button.addEventListener('click', async () => {
                const text = button.dataset.copyText
                if (!text) return
                try {
                    await navigator.clipboard.writeText(text)
                } catch {
                    return
                }
                const label = button.innerHTML
                button.dataset.copied = ''
                button.textContent = 'Copied!'
                window.setTimeout(() => {
                    delete button.dataset.copied
                    button.innerHTML = label
                }, 1500)
            })
        })
}

// "Copy page" in the page actions: [data-copy-page] holds the address of the page's Markdown. It stays hidden without script
// or a clipboard, because it cannot work then; the "View as Markdown" link beside it still does.
export function initCopyPage(scope: ParentNode = document) {
    scope
        .querySelectorAll<HTMLButtonElement>(
            '.page-actions button[data-copy-page]:not([data-copy-page-bound])'
        )
        .forEach((button) => {
            if (!navigator.clipboard) return
            button.dataset.copyPageBound = ''
            button.hidden = false
            button.addEventListener('click', async () => {
                const url = button.dataset.copyPage
                if (!url || button.dataset.copied !== undefined) return
                try {
                    const response = await fetch(url)
                    if (!response.ok) return
                    await navigator.clipboard.writeText(await response.text())
                } catch {
                    return
                }
                // The wide button has a label; the icon in the narrow row has a tooltip.
                const label = button.querySelector<HTMLElement>(
                    '.page-actions__label'
                )
                const tip = button.dataset.tip
                const original = label?.textContent ?? null
                button.dataset.copied = ''
                if (label) label.textContent = 'Copied'
                if (tip) button.dataset.tip = 'Copied'
                window.setTimeout(() => {
                    delete button.dataset.copied
                    if (label && original !== null) label.textContent = original
                    if (tip) button.dataset.tip = tip
                }, 1500)
            })
        })
}
