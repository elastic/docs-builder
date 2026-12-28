import { cardMatches, initCodexFilter } from './codex-filter'
import { beforeEach, describe, expect, it } from 'vitest'

function page() {
    document.body.innerHTML = `
    <div data-codex-sections>
      <div data-codex-filter hidden>
        <input data-codex-filter-input>
        <button data-codex-filter-group="all" aria-pressed="true">All</button>
        <button data-codex-filter-group="g1" aria-pressed="false">One</button>
        <button data-codex-filter-group="other" aria-pressed="false">Other</button>
      </div>
      <section data-codex-section="g1"><span data-codex-count>2</span>
        <a data-codex-card>Alpha docs /r/alpha</a><a data-codex-card>Beta docs /r/beta</a></section>
      <section data-codex-section="other"><span data-codex-count>1</span>
        <a data-codex-card>Gamma docs /r/gamma</a></section>
      <p data-codex-empty hidden>No match</p>
    </div>`
    initCodexFilter()
}
const cards = () =>
    Array.from(document.querySelectorAll<HTMLElement>('[data-codex-card]'))
const typeQuery = (value: string) => {
    const input = document.querySelector<HTMLInputElement>(
        '[data-codex-filter-input]'
    )!
    input.value = value
    input.dispatchEvent(new Event('input'))
}

describe('codex filter', () => {
    beforeEach(page)

    it('matches on any text of the card, ignoring case', () => {
        expect(cardMatches('Alpha docs /r/alpha', 'ALPHA')).toBe(true)
        expect(cardMatches('Alpha docs /r/alpha', 'zeta')).toBe(false)
    })

    it('reveals the bar once script can drive it', () => {
        expect(
            document.querySelector<HTMLElement>('[data-codex-filter]')!.hidden
        ).toBe(false)
    })

    it('hides cards and the group they leave empty while typing', () => {
        typeQuery('gamma')
        expect(cards().map((c) => c.hidden)).toEqual([true, true, false])
        expect(
            document.querySelector<HTMLElement>('[data-codex-section="g1"]')!
                .hidden
        ).toBe(true)
        expect(
            document.querySelector(
                '[data-codex-section="other"] [data-codex-count]'
            )!.textContent
        ).toBe('1')
    })

    it('narrows to one group from its chip and marks the chip pressed', () => {
        document
            .querySelector<HTMLButtonElement>('[data-codex-filter-group="g1"]')!
            .click()
        expect(cards().map((c) => c.hidden)).toEqual([false, false, true])
        expect(
            document
                .querySelector('[data-codex-filter-group="g1"]')!
                .getAttribute('aria-pressed')
        ).toBe('true')
        expect(
            document
                .querySelector('[data-codex-filter-group="all"]')!
                .getAttribute('aria-pressed')
        ).toBe('false')
    })

    it('says so when nothing matches, and updates the group count', () => {
        typeQuery('alpha')
        expect(
            document.querySelector(
                '[data-codex-section="g1"] [data-codex-count]'
            )!.textContent
        ).toBe('1')
        typeQuery('nothing at all')
        expect(
            document.querySelector<HTMLElement>('[data-codex-empty]')!.hidden
        ).toBe(false)
    })
})
