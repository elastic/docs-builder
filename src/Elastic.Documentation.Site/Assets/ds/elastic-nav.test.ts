import { syncElasticNavTheme } from './elastic-nav'
import { beforeEach, describe, expect, it } from 'vitest'

describe('syncElasticNavTheme', () => {
    beforeEach(() => {
        document.body.innerHTML = '<div id="elastic-nav"></div>'
        delete document.documentElement.dataset.theme
    })

    const nav = () => document.getElementById('elastic-nav')!

    it.each(['dark', 'black'])('tells the masthead dark for %s', (theme) => {
        document.documentElement.dataset.theme = theme

        syncElasticNavTheme()

        expect(nav().dataset.theme).toBe('dark')
    })

    it('leaves the masthead as shipped in light', () => {
        nav().dataset.theme = 'dark'
        document.documentElement.dataset.theme = 'light'

        syncElasticNavTheme()

        expect(nav().dataset.theme).toBeUndefined()
    })

    it('moves the theme the masthead stamped on its slot along with the page', () => {
        document.body.innerHTML =
            '<div id="slot"><div id="elastic-nav"></div></div>'
        const slot = document.getElementById('slot')!
        slot.dataset.theme = 'dark'
        document.documentElement.dataset.theme = 'light'

        syncElasticNavTheme()

        expect(slot.dataset.theme).toBe('light')

        document.documentElement.dataset.theme = 'black'
        syncElasticNavTheme()

        expect(slot.dataset.theme).toBe('dark')
    })

    it('leaves a slot the masthead did not stamp alone', () => {
        document.body.innerHTML =
            '<div id="slot"><div id="elastic-nav"></div></div>'
        document.documentElement.dataset.theme = 'dark'

        syncElasticNavTheme()

        expect(document.getElementById('slot')!.dataset.theme).toBeUndefined()
    })

    it('does nothing without a masthead', () => {
        document.body.innerHTML = ''
        document.documentElement.dataset.theme = 'dark'

        expect(() => syncElasticNavTheme()).not.toThrow()
    })
})
