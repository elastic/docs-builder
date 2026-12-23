import { applyPref, initPreferences, readPref } from './preferences'

function system(contrastMore: boolean, reducedMotion: boolean) {
    window.matchMedia = vi.fn().mockImplementation((query: string) => ({
        matches: query.includes('contrast')
            ? contrastMore
            : query.includes('reduced-motion')
              ? reducedMotion
              : false,
        addEventListener: vi.fn(),
    })) as unknown as typeof window.matchMedia
}

const control = `
<div class="theme-switch">
  <input type="radio" name="t" value="light" data-pref="theme">
  <input type="radio" name="t" value="black" data-pref="theme">
  <input type="radio" name="t" value="system" data-pref="theme">
  <input type="radio" name="c" value="more" data-pref="contrast">
  <input type="radio" name="c" value="system" data-pref="contrast">
  <input type="radio" name="m" value="reduce" data-pref="motion">
  <input type="radio" name="m" value="system" data-pref="motion">
</div>`

describe('preferences', () => {
    beforeEach(() => {
        localStorage.clear()
        for (const key of ['theme', 'contrast', 'motion'])
            delete document.documentElement.dataset[key]
        system(false, false)
        document.body.innerHTML = control
    })

    it('stores a pinned theme, including black, and follows the device for system', () => {
        applyPref('theme', 'black')

        expect(document.documentElement.dataset.theme).toBe('black')
        expect(localStorage.getItem('docs-theme')).toBe('black')

        applyPref('theme', 'system')

        expect(document.documentElement.dataset.theme).toBe('light')
        expect(localStorage.getItem('docs-theme')).toBeNull()
    })

    it('stores a pinned family and forgets the default one', () => {
        applyPref('family', 'aurora-mono')

        expect(localStorage.getItem('docs-family')).toBe('aurora-mono')

        applyPref('family', 'aurora')

        expect(document.documentElement.dataset.family).toBe('aurora')
        expect(localStorage.getItem('docs-family')).toBeNull()
    })

    it('falls back to the default family for a stored value that is not one', () => {
        localStorage.setItem('docs-family', 'neon')

        expect(readPref('family')).toBe('aurora')
    })

    it('resolves contrast and motion from the device for system', () => {
        system(true, true)

        applyPref('contrast', 'system')
        applyPref('motion', 'system')

        expect(document.documentElement.dataset.contrast).toBe('more')
        expect(document.documentElement.dataset.motion).toBe('reduce')
    })

    it('ignores a stored value that is not a choice', () => {
        localStorage.setItem('docs-theme', 'sepia')

        expect(readPref('theme')).toBe('system')
    })

    it('shows the saved choices in the control and applies a change', () => {
        localStorage.setItem('docs-theme', 'light')
        initPreferences()
        const radios = (value: string, pref: string) =>
            document.querySelector<HTMLInputElement>(
                `input[data-pref="${pref}"][value="${value}"]`
            )!

        expect(radios('light', 'theme').checked).toBe(true)
        expect(radios('system', 'contrast').checked).toBe(true)

        radios('black', 'theme').checked = true
        radios('black', 'theme').dispatchEvent(new Event('change'))

        expect(document.documentElement.dataset.theme).toBe('black')
    })
    it('flips between light and dark from the toggle and keeps the radios in step', () => {
        document.body.innerHTML = control.replace(
            '<div class="theme-switch">',
            '<div class="theme-switch"><button type="button" data-theme-toggle></button>'
        )
        document.documentElement.dataset.theme = 'light'
        initPreferences()
        const toggle = document.querySelector<HTMLElement>(
            '[data-theme-toggle]'
        )!

        toggle.click()

        expect(document.documentElement.dataset.theme).toBe('dark')
        expect(localStorage.getItem('docs-theme')).toBe('dark')

        toggle.click()

        expect(document.documentElement.dataset.theme).toBe('light')
        expect(
            document.querySelector<HTMLInputElement>('input[value="light"]')!
                .checked
        ).toBe(true)
    })
})

describe('Aurora Mono', () => {
    it('is Aurora with a mono type attribute, and the attribute goes away for any other look', () => {
        applyPref('family', 'aurora-mono')
        expect(document.documentElement.dataset.family).toBe('aurora')
        expect(document.documentElement.dataset.type).toBe('mono')
        expect(localStorage.getItem('docs-family')).toBe('aurora-mono')

        applyPref('family', 'aurora')
        expect(document.documentElement.dataset.family).toBe('aurora')
        expect(document.documentElement.dataset.type).toBeUndefined()
    })
})

describe('light code', () => {
    it('is stored only when light, and the switches in the code blocks follow it', () => {
        document.body.innerHTML =
            '<figure><button data-code-theme hidden aria-pressed="false"></button></figure>'
        initPreferences()
        const button =
            document.querySelector<HTMLButtonElement>('[data-code-theme]')!

        expect(button.hidden).toBe(false)

        button.click()

        expect(document.documentElement.dataset.code).toBe('light')
        expect(localStorage.getItem('docs-code')).toBe('light')
        expect(button.getAttribute('aria-pressed')).toBe('true')

        button.click()

        expect(document.documentElement.dataset.code).toBe('dark')
        expect(localStorage.getItem('docs-code')).toBeNull()
        expect(button.getAttribute('aria-pressed')).toBe('false')
    })
})
