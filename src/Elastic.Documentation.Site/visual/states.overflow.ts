import { expect, Page, test } from '@playwright/test'
import { mkdirSync } from 'node:fs'

// Every whole-page preview of the style guide, in every family and mode, at every width: nothing may leak past the window, and
// nothing in the nav or the content may poke out of its column. OVERFLOW_FULL=1 runs the whole matrix; the default is a sample that
// still covers each family, both light and dark, and a phone, a tablet and a laptop.
const full = process.env.OVERFLOW_FULL === '1'
const families = ['aurora', 'aurora-mono']
const modes = full ? ['light', 'dark', 'black'] : ['light', 'dark']
const widths = full ? [360, 390, 760, 861, 1100, 1440, 1920] : [360, 760, 1440]
const shots = process.env.OVERFLOW_SHOTS
    ? '../../.artifacts/visual/themes'
    : null

type Leak = { selector: string; right: number; limit: number }

async function leaks(page: Page): Promise<Leak[]> {
    return page.evaluate(() => {
        const out: Leak[] = []
        const name = (e: Element) =>
            e.tagName.toLowerCase() +
            (e.id ? `#${e.id}` : '') +
            (typeof e.className === 'string' && e.className
                ? '.' + e.className.trim().split(/\s+/).slice(0, 2).join('.')
                : '')
        // An element inside a box that scrolls or clips on its own may be as wide as it likes.
        const contained = (e: Element, root: Element) => {
            for (
                let p = e.parentElement;
                p && p !== root;
                p = p.parentElement
            ) {
                const o = getComputedStyle(p).overflowX
                if (
                    o === 'auto' ||
                    o === 'scroll' ||
                    o === 'hidden' ||
                    o === 'clip'
                )
                    return true
            }
            return false
        }
        const check = (root: Element, limit: number) => {
            root.querySelectorAll('*').forEach((e) => {
                const r = e.getBoundingClientRect()
                if (r.width === 0 || r.height === 0) return
                if (getComputedStyle(e).position === 'fixed') return
                if (r.right > limit + 1 && !contained(e, root))
                    out.push({
                        selector: name(e),
                        right: Math.round(r.right),
                        limit: Math.round(limit),
                    })
            })
        }
        const doc = document.documentElement
        if (doc.scrollWidth > innerWidth)
            out.push({
                selector: 'html',
                right: doc.scrollWidth,
                limit: innerWidth,
            })
        // The injected masthead is third-party markup that wraps itself; the page's own regions are checked.
        document
            .querySelectorAll('.layout__nav, .layout__content, .layout__rail')
            .forEach((region) =>
                check(region, region.getBoundingClientRect().right)
            )
        return out.slice(0, 8)
    })
}

// Real pages of the docs being served, which carry the wide tables, code and images the previews do not.
const docs = [
    '/',
    '/syntax/code',
    '/syntax/tables',
    '/syntax/tabs',
    '/syntax/admonitions',
    '/syntax/images',
    '/syntax/card-group',
    '/syntax/hero',
]

let ids: string[] = []

test.beforeAll(async ({ request }) => {
    const html = await (await request.get('/style-guide/states')).text()
    ids = [
        ...html.matchAll(/href="\/style-guide\/state\/(preview\/[^"?]+)"/g),
    ].map((m) => m[1])
    ids = [...new Set(ids)]
    expect(ids.length, 'the states page lists previews').toBeGreaterThan(20)
})

for (const family of families)
    for (const mode of modes)
        for (const width of widths)
            test(`${family} ${mode} ${width}px: no preview overflows`, async ({
                page,
            }) => {
                await page.setViewportSize({ width, height: 900 })
                const failures: string[] = []
                const targets = [
                    ...ids.map((id) => ({
                        id,
                        url: `/style-guide/state/${id}?family=${family}&theme=${mode}`,
                    })),
                    // The docs take their look from the saved choice, so it is written before the page loads.
                    ...docs.map((id) => ({ id: `docs${id}`, url: id })),
                ]
                await page.addInitScript(
                    ([f, m]) => {
                        localStorage.setItem('docs-family', f)
                        localStorage.setItem('docs-theme', m)
                    },
                    [family, mode]
                )
                for (const { id, url } of targets) {
                    await page.goto(url, { waitUntil: 'domcontentloaded' })
                    await page.waitForLoadState('load')
                    const found = await leaks(page)
                    if (found.length)
                        failures.push(
                            `${id}: ` +
                                found
                                    .map(
                                        (l) =>
                                            `${l.selector} right=${l.right} > ${l.limit}`
                                    )
                                    .join('; ')
                        )
                    if (shots) {
                        mkdirSync(shots, { recursive: true })
                        await page.screenshot({
                            path: `${shots}/${id.replaceAll('/', '-')}-${family}-${mode}-${width}.png`,
                        })
                    }
                }
                expect(failures, failures.join('\n')).toEqual([])
            })
