// The reader's display preferences: theme, contrast and motion. Each is one of its choices or "system", which follows the device.
// The head script has already applied the saved choices before first paint; this module is the control that changes them.
// The control is plain radios (data-pref names the preference, value the choice) inside .theme-switch, so it does nothing without script.
// The menu that holds them is a popover: the browser opens and closes it.
export type Pref = 'family' | 'theme' | 'contrast' | 'motion' | 'code'

const storageKeys: Record<Pref, string> = {
    family: 'docs-family',
    theme: 'docs-theme',
    contrast: 'docs-contrast',
    motion: 'docs-motion',
    code: 'docs-code',
}

const choices: Record<Pref, readonly string[]> = {
    family: ['aurora', 'aurora-mono'],
    theme: ['light', 'dark', 'black'],
    contrast: ['normal', 'more'],
    motion: ['full', 'reduce'],
    code: ['dark', 'light'],
}

function matches(query: string): boolean {
    return window.matchMedia?.(query).matches ?? false
}

// The look has no "system": it is a choice of design, so it falls back to the default family.
const defaultChoice = (pref: Pref) =>
    pref === 'family' ? 'aurora' : pref === 'code' ? 'dark' : 'system'

export function readPref(pref: Pref): string {
    try {
        const stored = localStorage.getItem(storageKeys[pref])
        return stored && choices[pref].includes(stored)
            ? stored
            : defaultChoice(pref)
    } catch {
        return defaultChoice(pref)
    }
}

// "System" is resolved from the device here, as the head script does, because the surface art keys off the resolved value.
function resolve(pref: Pref, choice: string): string {
    if (choice !== 'system') return choice
    if (pref === 'family') return 'aurora'
    if (pref === 'theme')
        return matches('(prefers-color-scheme: dark)') ? 'dark' : 'light'
    if (pref === 'contrast')
        return matches('(prefers-contrast: more)') ? 'more' : 'normal'
    return matches('(prefers-reduced-motion: reduce)') ? 'reduce' : 'full'
}

// The light-code switches in code block headers show the stored choice, on every block at once.
function syncCodeButtons(choice: string) {
    document
        .querySelectorAll<HTMLElement>('[data-code-theme]')
        .forEach((button) =>
            button.setAttribute('aria-pressed', String(choice === 'light'))
        )
}

export function applyPref(
    pref: Pref,
    choice: string,
    root: HTMLElement = document.documentElement
) {
    const resolved = resolve(pref, choice)
    if (pref === 'family') {
        // Aurora Mono is Aurora with a monospace type face: same family, one more attribute.
        const [family, type] = resolved.split('-')
        root.dataset.family = family
        if (type) root.dataset.type = type
        else delete root.dataset.type
    } else root.dataset[pref] = resolved
    if (pref === 'code') syncCodeButtons(resolved)
    try {
        if (choice === defaultChoice(pref))
            localStorage.removeItem(storageKeys[pref])
        else localStorage.setItem(storageKeys[pref], choice)
    } catch {
        // storage unavailable: the choice still applies for this page view
    }
}

let followingSystem = false

// With "system" chosen, the page follows the device as its setting changes.
function followSystem() {
    if (followingSystem) return
    followingSystem = true
    const follow = (pref: Pref, query: string) =>
        window.matchMedia?.(query).addEventListener?.('change', () => {
            if (readPref(pref) === 'system') applyPref(pref, 'system')
        })
    follow('theme', '(prefers-color-scheme: dark)')
    follow('contrast', '(prefers-contrast: more)')
    follow('motion', '(prefers-reduced-motion: reduce)')
    // Another tab, or the style guide page that frames this one, changed a choice: follow it.
    window.addEventListener('storage', () => {
        for (const pref of Object.keys(storageKeys) as Pref[])
            applyPref(pref, readPref(pref))
    })
}

// Every theme control on the page shows the same choice, so the radios follow a change made elsewhere.
function syncRadios(pref: Pref, choice: string) {
    document
        .querySelectorAll<HTMLInputElement>(
            `.theme-switch input[data-pref="${pref}"]`
        )
        .forEach((radio) => {
            radio.checked = radio.value === choice
        })
}

export function initPreferences(scope: ParentNode = document) {
    followSystem()
    scope
        .querySelectorAll<HTMLButtonElement>(
            '[data-code-theme]:not([data-code-bound])'
        )
        .forEach((button) => {
            button.dataset.codeBound = ''
            button.hidden = false
            button.setAttribute(
                'aria-pressed',
                String(readPref('code') === 'light')
            )
            button.addEventListener('click', () =>
                applyPref(
                    'code',
                    readPref('code') === 'light' ? 'dark' : 'light'
                )
            )
        })
    scope
        .querySelectorAll<HTMLElement>('.theme-switch:not([data-pref-bound])')
        .forEach((control) => {
            control.dataset.prefBound = ''
            control
                .querySelector<HTMLElement>('[data-theme-toggle]')
                ?.addEventListener('click', () => {
                    const next =
                        document.documentElement.dataset.theme === 'light'
                            ? 'dark'
                            : 'light'
                    applyPref('theme', next)
                    syncRadios('theme', next)
                })
            control
                .querySelectorAll<HTMLInputElement>('input[data-pref]')
                .forEach((radio) => {
                    const pref = radio.dataset.pref as Pref
                    radio.checked = readPref(pref) === radio.value
                    radio.addEventListener('change', () => {
                        if (radio.checked) applyPref(pref, radio.value)
                    })
                })
        })
}
