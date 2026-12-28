import { syncSiteHeader } from './site-header-sync'

const header = (cls: string) =>
    `<header class="${cls}" id="site-header"></header>`

describe('site header sync', () => {
    beforeEach(() => {
        document.body.innerHTML = header('site-header site-header--bare')
    })

    it('takes the full header from a page that has one and binds it', () => {
        const bind = vi.fn()

        const changed = syncSiteHeader(
            `<html><body>${header('site-header site-header--dark')}</body></html>`,
            bind
        )

        expect(changed).toBe(true)
        expect(document.getElementById('site-header')!.className).toBe(
            'site-header site-header--dark'
        )
        expect(bind).toHaveBeenCalledOnce()
    })

    it('keeps the header when the destination has the same kind', () => {
        const bind = vi.fn()

        const changed = syncSiteHeader(
            `<html><body>${header('site-header site-header--bare')}</body></html>`,
            bind
        )

        expect(changed).toBe(false)
        expect(bind).not.toHaveBeenCalled()
    })

    it('leaves the header alone when the response has none', () => {
        expect(syncSiteHeader('<div>a search result</div>', vi.fn())).toBe(
            false
        )
    })
})
