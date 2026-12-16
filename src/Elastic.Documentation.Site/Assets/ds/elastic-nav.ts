// The elastic.co masthead has a dark mode of its own, keyed on data-theme="dark" and nothing else. True black is a dark theme here,
// so the masthead is told "dark" for both; the surfaces under it are painted by patterns/elastic-nav.css from the page's roles.
const darkThemes = ['dark', 'black']

export function syncElasticNavTheme(
    root: HTMLElement = document.documentElement
) {
    const nav = document.getElementById('elastic-nav')
    if (!nav) return
    if (darkThemes.includes(root.dataset.theme ?? ''))
        nav.dataset.theme = 'dark'
    else delete nav.dataset.theme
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
