// Entry point of the design-system bundle, loaded instead of main.ts when NAVIGATION_PREVIEW is on.
// Everything here is progressive enhancement: pages are complete HTML without it. Enhancements bind to data-* attributes,
// never to styling classes, so a theme can rewrite the CSS without touching behaviour.
import { bindApiBetaBanner } from './api-beta-banner'
import { initApiChromeSync } from './api-chrome-sync'
import { initApiColumnResize } from './api-column-resize'
import { initAppliesPopovers } from './ds/applies-popover'
import { initAskAi } from './ds/ask-ai'
import { initCarousels } from './ds/carousel'
import { initCodexFilter } from './ds/codex-filter'
import { initCopyButtons, initCopyPage, initCopyText } from './ds/copy'
import { initDiagnostics } from './ds/diagnostics'
import {
    initDocsBarScrolled,
    initDocsBarSync,
    initDocsBarTitle,
    placeDocsBar,
} from './ds/docs-bar'
import { initElasticNavTheme } from './ds/elastic-nav'
import { initFeedback } from './ds/feedback'
import { initFinders } from './ds/finder'
import { initLightboxes } from './ds/lightbox'
import { initListings } from './ds/listing'
import { bindDrawerFocus, initNav } from './ds/nav'
import { initNavFilter } from './ds/nav-filter'
import { initFlyoutResize, initFlyouts, initToasts } from './ds/overlays'
import { placePageActions } from './ds/page-actions'
import { initPageJumpers } from './ds/page-jumper'
import { bindPointerGlow } from './ds/pointer-glow'
import { initPreferences } from './ds/preferences'
import { bindRailHeads } from './ds/rail-head'
import './ds/runtime'
import { bindSearchShortcut, initSearch } from './ds/search'
import { initSearchPage } from './ds/search-page'
import { initSiteHeaderSync } from './ds/site-header-sync'
import { initTabGlides } from './ds/tab-glide'
import { initTabSync } from './ds/tabs'
import { initToc } from './ds/toc'
import { initVectorSizing } from './ds/vector-sizing'

// The filterable table is already framework-free, so the design system loads it as it is.
async function loadFilterableTables(scope: ParentNode) {
    if (customElements.get('filterable-table')) return
    if (scope.querySelector('filterable-table'))
        await import('./web-components/FilterableTable')
}

// So is the Storybook embed, which loads a story's own bundle into the page.
async function loadStorybookStories(scope: ParentNode) {
    if (customElements.get('storybook-story')) return
    if (scope.querySelector('storybook-story'))
        await import('./web-components/StorybookStory/StorybookStoryComponent')
}

function init(scope: ParentNode = document) {
    initPreferences(scope)
    initFinders(scope)
    initElasticNavTheme()
    initTabSync(scope)
    initCopyButtons(scope)
    initCopyText(scope)
    initCopyPage(scope)
    placePageActions(scope)
    placeDocsBar()
    initDocsBarTitle()
    initDocsBarScrolled()
    initAppliesPopovers(scope)
    initFeedback(scope)
    initSearch(scope)
    initSearchPage(scope)
    initNav(scope)
    initNavFilter(scope)
    initCodexFilter(scope)
    initToc(scope)
    initApiColumnResize()
    initVectorSizing(scope)
    initDiagnostics(scope)
    initListings(scope)
    initToasts(scope)
    initFlyouts(scope)
    initFlyoutResize(scope)
    initPageJumpers(scope)
    initAskAi(scope)
    initLightboxes(scope)
    initCarousels(scope)
    initTabGlides(scope)
    void loadFilterableTables(scope)
    void loadStorybookStories(scope)
}

// The banner sits outside #main-container, so htmx:load does not reach a banner that navigation brings in.
bindApiBetaBanner((banner) => init(banner))
initDocsBarSync()
initSiteHeaderSync((header) => init(header))
initApiChromeSync()
bindSearchShortcut()
bindDrawerFocus()
bindPointerGlow()
bindRailHeads()
document.addEventListener('DOMContentLoaded', () => init())
// htmx swaps #main-container; re-bind inside the swapped content
document.addEventListener('htmx:load', (event) => {
    const target = event.target
    if (target instanceof Element) init(target)
})
