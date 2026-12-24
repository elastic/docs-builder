import { placePageActions } from './page-actions'
import { beforeEach, describe, expect, it, vi } from 'vitest'

function setWidth(narrow: boolean) {
    window.matchMedia = vi.fn().mockImplementation(() => ({
        matches: narrow,
        addEventListener: vi.fn(),
    })) as unknown as typeof window.matchMedia
}

describe('placePageActions', () => {
    beforeEach(() => {
        document.body.innerHTML = `
            <article id="markdown-content"><h1>Title</h1><p>Body</p></article>
            <aside class="layout__rail"><div class="toc"></div><div class="page-actions"></div></aside>`
    })

    it('puts the actions right after the title when narrow', () => {
        setWidth(true)
        placePageActions(document)
        expect(
            document.querySelector('h1')?.nextElementSibling?.className
        ).toBe('page-actions')
    })

    it('returns the actions to the top of the rail when wide again', () => {
        setWidth(true)
        placePageActions(document)
        setWidth(false)
        placePageActions(document)
        expect(
            document.querySelector('.layout__rail')?.firstElementChild
                ?.className
        ).toBe('page-actions')
        expect(document.querySelector('h1')?.nextElementSibling?.tagName).toBe(
            'P'
        )
    })
})
