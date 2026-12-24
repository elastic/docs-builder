// The elastic.co masthead has a dark mode of its own, keyed on data-theme="dark" and nothing else. True black is a dark theme here,
// so the masthead is told "dark" for both; the surfaces under it are painted by patterns/elastic-nav.css from the page's roles.
const darkThemes = ['dark', 'black']

export function syncElasticNavTheme(
    root: HTMLElement = document.documentElement
) {
    const nav = document.getElementById('elastic-nav')
    if (!nav) return
    const dark = darkThemes.includes(root.dataset.theme ?? '')
    if (dark) nav.dataset.theme = 'dark'
    else delete nav.dataset.theme
    // The masthead's script stamps the theme it loaded in onto the slot around it, and never updates it. A stale "dark" there
    // keeps its text white after the page goes light, so the stamp follows the page too.
    const slot = nav.parentElement
    if (slot?.hasAttribute('data-theme'))
        slot.dataset.theme = dark ? 'dark' : 'light'
}

let observing = false

export function initElasticNavTheme() {
    syncElasticNavTheme()
    if (observing) return
    observing = true
    new MutationObserver(() => syncElasticNavTheme()).observe(
        document.documentElement,
        { attributes: true, attributeFilter: ['data-theme'] }
    )
}
