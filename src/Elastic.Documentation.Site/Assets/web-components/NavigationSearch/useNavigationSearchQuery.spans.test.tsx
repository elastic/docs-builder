import { config } from '../../config'
import * as logging from '../../telemetry/logging'
import { resetCooldownStore } from '../../test-utils/stores'
import { navigationSearchStore } from './navigationSearch.store'
import { useNavigationSearchQuery } from './useNavigationSearchQuery'
import {
    context,
    ROOT_CONTEXT,
    trace,
    type Context,
    type ContextManager,
    type Span,
} from '@opentelemetry/api'
import {
    focusManager,
    onlineManager,
    QueryClient,
    QueryClientProvider,
} from '@tanstack/react-query'
import { act, renderHook, waitFor } from '@testing-library/react'
import type { ReactNode } from 'react'

vi.mock('../../telemetry/logging', async () =>
    (await import('../../test-utils/mocks')).logging()
)

interface RecordedSpan {
    name: string
    spanId: string
    attributes: Record<string, unknown>
}

// A recording span stands in for the SDK, so the tests can count spans and read their attributes.
// It is also the active span while its callback runs, as the real `traceSpan` makes it.
const spans = vi.hoisted(() => [] as RecordedSpan[])
vi.mock('../../telemetry/tracing', () => ({
    traceSpan: vi.fn(
        async (name: string, fn: (span: Span) => Promise<unknown>) => {
            const attributes: Record<string, unknown> = {}
            const spanId = `${spans.length + 1}`.padStart(16, '0')
            spans.push({ name, spanId, attributes })
            const span = {
                setAttribute: (key: string, value: unknown) => {
                    attributes[key] = value
                },
                spanContext: () => ({
                    traceId: '1'.padStart(32, '0'),
                    spanId,
                    traceFlags: 1,
                }),
            } as unknown as Span
            return context.with(trace.setSpan(context.active(), span), () =>
                fn(span)
            )
        }
    ),
}))

// The SDK registers a context manager, and without one `context.with` does nothing. This one keeps the
// active context for the synchronous part of a callback, which is where `fetch` starts.
class StackContextManager implements ContextManager {
    private stack: Context[] = [ROOT_CONTEXT]
    active = () => this.stack[this.stack.length - 1]
    with<A extends unknown[], F extends (...args: A) => ReturnType<F>>(
        ctx: Context,
        fn: F,
        thisArg?: ThisParameterType<F>,
        ...args: A
    ): ReturnType<F> {
        this.stack.push(ctx)
        try {
            return fn.call(thisArg, ...args)
        } finally {
            this.stack.pop()
        }
    }
    bind = <T,>(_ctx: Context, target: T): T => target
    enable = () => this
    disable = () => this
}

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
    beforeAll(() => {
        context.setGlobalContextManager(new StackContextManager())
    })

    afterAll(() => {
        context.disable()
    })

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
        history.pushState({}, '', '/')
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
        const activeSpanIds: Array<string | undefined> = []
        fetchMock.mockImplementation(async () => {
            activeSpanIds.push(
                trace.getSpan(context.active())?.spanContext().spanId
            )
            if (activeSpanIds.length === 1) {
                throw new TypeError(
                    'NetworkError when attempting to fetch resource.'
                )
            }
            return new Response(JSON.stringify(searchResponse))
        })
        const { result } = renderSearch('golf')

        await waitFor(() => expect(result.current.isSuccess).toBe(true), {
            timeout: 3000,
        })

        expect(fetchMock).toHaveBeenCalledTimes(2)
        expect(searchSpans()).toHaveLength(1)
        expect(searchSpans()[0].attributes).toMatchObject({
            'navigation_search.results.total': 316,
        })
        // Both attempts start under the one span, so both requests join its trace.
        expect(activeSpanIds).toEqual([
            searchSpans()[0].spanId,
            searchSpans()[0].spanId,
        ])
    })

    it('waits for the network before it retries a search that failed offline', async () => {
        fetchMock.mockImplementationOnce(async () => {
            onlineManager.setOnline(false)
            throw new TypeError(
                'NetworkError when attempting to fetch resource.'
            )
        })
        const { result } = renderSearch('hotel')

        // The first retry is due after 1 s. Offline, it must hold.
        await new Promise((resolve) => setTimeout(resolve, 1300))
        expect(fetchMock).toHaveBeenCalledTimes(1)

        onlineManager.setOnline(true)
        await waitFor(() => expect(result.current.isSuccess).toBe(true))

        expect(fetchMock).toHaveBeenCalledTimes(2)
        expect(searchSpans()).toHaveLength(1)
    })

    it('emits no span when an htmx swap moves the same term to another API scope', async () => {
        const root = config.rootPath.replace(/\/$/, '')
        history.pushState({}, '', `${root}/api/elasticsearch/`)
        const { result, rerender } = renderSearch('india')
        await waitFor(() => expect(result.current.isSuccess).toBe(true))

        history.pushState({}, '', `${root}/api/kibana/`)
        rerender()
        await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
        await waitFor(() => expect(result.current.isFetching).toBe(false))

        expect(searchSpans()).toHaveLength(1)
    })

    it('shows loading, and reports no error, while the first keystroke waits out the debounce', async () => {
        const { result } = renderSearch('')
        expect(fetchMock).not.toHaveBeenCalled()

        act(() =>
            navigationSearchStore.getState().actions.setSearchTerm('juliet')
        )

        expect(result.current.isLoading).toBe(true)
        await waitFor(() => expect(result.current.isSuccess).toBe(true))
        expect(logging.logError).not.toHaveBeenCalled()
        expect(fetchMock).toHaveBeenCalledTimes(1)
        expect(searchSpans()).toHaveLength(1)
    })
})
