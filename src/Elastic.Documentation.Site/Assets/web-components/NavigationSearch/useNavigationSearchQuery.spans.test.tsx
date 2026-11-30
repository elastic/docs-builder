import { resetCooldownStore } from '../../test-utils/stores'
import { navigationSearchStore } from './navigationSearch.store'
import { useNavigationSearchQuery } from './useNavigationSearchQuery'
import {
    focusManager,
    onlineManager,
    QueryClient,
    QueryClientProvider,
} from '@tanstack/react-query'
import { renderHook, waitFor } from '@testing-library/react'
import type { ReactNode } from 'react'

vi.mock('../../telemetry/logging', async () =>
    (await import('../../test-utils/mocks')).logging()
)

// A recording span stands in for the SDK, so the tests can count spans and read their attributes.
const spans = vi.hoisted(
    () => [] as Array<{ name: string; attributes: Record<string, unknown> }>
)
vi.mock('../../telemetry/tracing', () => ({
    traceSpan: vi.fn(
        async (
            name: string,
            fn: (span: {
                setAttribute: (key: string, value: unknown) => void
            }) => Promise<unknown>
        ) => {
            const attributes: Record<string, unknown> = {}
            spans.push({ name, attributes })
            return fn({
                setAttribute: (key, value) => {
                    attributes[key] = value
                },
            })
        }
    ),
}))

const searchResponse = {
    results: [],
    totalResults: 316,
    pageCount: 16,
    pageNumber: 1,
    pageSize: 20,
}

const fetchMock = vi.fn()

// Each test types a term of its own: the last reported search is module state that lives as long as the tab.
const renderSearch = (term: string, client = new QueryClient()) => {
    navigationSearchStore.getState().actions.setSearchTerm(term)
    const wrapper = ({ children }: { children: ReactNode }) => (
        <QueryClientProvider client={client}>{children}</QueryClientProvider>
    )
    return {
        client,
        ...renderHook(() => useNavigationSearchQuery('api'), { wrapper }),
    }
}

const searchSpans = () => spans.filter((s) => s.name === 'navigation_search')

/** Moves the clock past the 5 minute staleTime, as an idle tab does overnight. */
const idleForTenMinutes = () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(Date.now() + 10 * 60 * 1000)
}

describe('navigation_search spans', () => {
    beforeEach(() => {
        spans.length = 0
        fetchMock.mockReset()
        fetchMock.mockImplementation(
            async () => new Response(JSON.stringify(searchResponse))
        )
        vi.stubGlobal('fetch', fetchMock)
        navigationSearchStore.getState().actions.clearSearchTerm()
        resetCooldownStore()
        onlineManager.setOnline(true)
    })

    afterEach(() => {
        vi.useRealTimers()
        vi.unstubAllGlobals()
    })

    it('emits exactly one span for a search, with the total filled in', async () => {
        const { result } = renderSearch('alpha')

        await waitFor(() => expect(result.current.isSuccess).toBe(true))

        expect(searchSpans()).toHaveLength(1)
        expect(searchSpans()[0].attributes).toMatchObject({
            'navigation_search.query': 'alpha',
            'navigation_search.page': 1,
            'navigation_search.results.total': 316,
        })
    })

    it.each([
        {
            event: 'the network comes back',
            term: 'bravo',
            fire: () => {
                onlineManager.setOnline(false)
                onlineManager.setOnline(true)
            },
        },
        {
            event: 'the tab regains focus',
            term: 'charlie',
            fire: () => {
                focusManager.setFocused(false)
                focusManager.setFocused(true)
            },
        },
    ])(
        'emits no span and no request when $event to a stale search',
        async ({ term, fire }) => {
            const { result } = renderSearch(term)
            await waitFor(() => expect(result.current.isSuccess).toBe(true))
            idleForTenMinutes()

            fire()
            await new Promise((resolve) => setTimeout(resolve, 50))

            expect(fetchMock).toHaveBeenCalledTimes(1)
            expect(searchSpans()).toHaveLength(1)
        }
    )

    it('emits no span when the search is fetched again after a remount', async () => {
        const first = renderSearch('delta')
        await waitFor(() => expect(first.result.current.isSuccess).toBe(true))
        first.unmount()
        first.client.clear()

        const second = renderSearch('delta', new QueryClient())
        await waitFor(() => expect(second.result.current.isSuccess).toBe(true))

        expect(fetchMock).toHaveBeenCalledTimes(2)
        expect(searchSpans()).toHaveLength(1)
    })

    it('emits one span per new search', async () => {
        const first = renderSearch('echo')
        await waitFor(() => expect(first.result.current.isSuccess).toBe(true))
        first.unmount()

        const second = renderSearch('foxtrot')
        await waitFor(() => expect(second.result.current.isSuccess).toBe(true))

        expect(
            searchSpans().map((s) => s.attributes['navigation_search.query'])
        ).toEqual(['echo', 'foxtrot'])
    })

    it('folds a network failure and its retry into one span with the total', async () => {
        fetchMock
            .mockRejectedValueOnce(
                new TypeError('NetworkError when attempting to fetch resource.')
            )
            .mockImplementation(
                async () => new Response(JSON.stringify(searchResponse))
            )
        const { result } = renderSearch('golf')

        await waitFor(() => expect(result.current.isSuccess).toBe(true), {
            timeout: 3000,
        })

        expect(fetchMock).toHaveBeenCalledTimes(2)
        expect(searchSpans()).toHaveLength(1)
        expect(searchSpans()[0].attributes).toMatchObject({
            'navigation_search.results.total': 316,
        })
    })
})
