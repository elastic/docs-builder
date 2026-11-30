import { config } from '../../config'
import { logError, logInfo, logWarn } from '../../telemetry/logging'
import {
    ATTR_NAVIGATION_SEARCH_QUERY,
    ATTR_NAVIGATION_SEARCH_QUERY_LENGTH,
    ATTR_NAVIGATION_SEARCH_RESULTS_TOTAL,
    ATTR_NAVIGATION_SEARCH_RETRY_AFTER,
    ATTR_ERROR_TYPE,
} from '../../telemetry/semconv'
import { traceSpan } from '../../telemetry/tracing'
import {
    createApiErrorFromResponse,
    shouldRetry,
    isApiError,
    isRateLimitError,
} from '../shared/errorHandling'
import { ApiError } from '../shared/errorHandling'
import { useApiPageSearchParams } from '../useApiPageSearchParams'
import { ApiPropertyResult, ApiRoute } from './apiPropertyResults'
import { usePageNumber, useSearchTerm } from './navigationSearch.store'
import {
    useIsNavigationSearchAwaitingNewInput,
    useNavigationSearchCooldownActions,
    useIsNavigationSearchCooldownActive,
} from './useNavigationSearchCooldown'
import { context } from '@opentelemetry/api'
import {
    keepPreviousData,
    onlineManager,
    useQuery,
    useQueryClient,
} from '@tanstack/react-query'
import { useDebounce } from '@uidotdev/usehooks'
import { useRef, useEffect, useCallback } from 'react'
import * as z from 'zod'

const SearchResultItemParent = z.object({
    url: z.string(),
    title: z.string(),
})

const SearchResultItem = z.object({
    type: z.enum(['docs', 'api']),
    url: z.string(),
    title: z.string(),
    description: z.string(),
    score: z.number(),
    parents: z.array(SearchResultItemParent),
    properties: z.array(ApiPropertyResult).optional(),
    routes: z.array(ApiRoute).optional(),
    deprecated: z.boolean().optional(),
    landing: z.boolean().optional(),
    page: z.boolean().optional(),
    apiKey: z.string().nullish(),
    product: z.string().nullish(),
})

export type SearchResultItem = z.infer<typeof SearchResultItem>

const SearchAggregations = z.object({
    type: z.record(z.string(), z.number()).optional(),
})

export const SearchResponse = z.object({
    results: z.array(SearchResultItem),
    totalResults: z.number(),
    pageCount: z.number(),
    pageNumber: z.number(),
    pageSize: z.number(),
    aggregations: SearchAggregations.optional(),
})

export type SearchResponse = z.infer<typeof SearchResponse>

export type TypeFilter = 'all' | 'docs' | 'api'

// The search this tab last reported. A fetch of the same search that nobody typed (a refetch after the tab
// remounts, or after the network comes back) is not a new user search, so it gets no span.
let lastTracedSearchKey: string | null = null

// The delay is react-query's default backoff, which it does not export.
const retryDelay = (failureCount: number, signal: AbortSignal) =>
    new Promise<void>((resolve, reject) => {
        const onAbort = () => {
            clearTimeout(timer)
            reject(signal.reason)
        }
        const timer = setTimeout(
            () => {
                signal.removeEventListener('abort', onAbort)
                resolve()
            },
            Math.min(1000 * 2 ** failureCount, 30000)
        )
        signal.addEventListener('abort', onAbort, { once: true })
    })

// Like react-query, a retry waits for the network instead of spending its attempts while the browser is offline.
const untilOnline = (signal: AbortSignal) =>
    new Promise<void>((resolve, reject) => {
        if (onlineManager.isOnline()) return resolve()
        const onAbort = () => {
            unsubscribe()
            reject(signal.reason)
        }
        const unsubscribe = onlineManager.subscribe((online) => {
            if (!online) return
            unsubscribe()
            signal.removeEventListener('abort', onAbort)
            resolve()
        })
        signal.addEventListener('abort', onAbort, { once: true })
    })

// Retries live here, not in react-query, so the attempts of one search share one span. A timer does not carry
// the active span across, so each attempt re-enters the context captured when the search started.
const withRetries = async <T>(
    attempt: () => Promise<T>,
    signal: AbortSignal
): Promise<T> => {
    const searchContext = context.active()
    for (let failureCount = 0; ; failureCount++) {
        try {
            return await context.with(searchContext, attempt)
        } catch (error) {
            if (signal.aborted || !shouldRetry(failureCount, error as ApiError))
                throw error
            await retryDelay(failureCount, signal)
            await untilOnline(signal)
        }
    }
}

export const useNavigationSearchQuery = (typeFilter: TypeFilter) => {
    const searchTerm = useSearchTerm()
    const pageNumber = usePageNumber() + 1
    const trimmedSearchTerm = searchTerm.trim()
    const debouncedSearchTerm = useDebounce(trimmedSearchTerm, 300)
    const isCooldownActive = useIsNavigationSearchCooldownActive()
    const awaitingNewInput = useIsNavigationSearchAwaitingNewInput()
    const { acknowledgeCooldownFinished } = useNavigationSearchCooldownActions()
    const previousSearchTermRef = useRef(debouncedSearchTerm)
    const queryClient = useQueryClient()

    useEffect(() => {
        if (previousSearchTermRef.current !== debouncedSearchTerm) {
            if (awaitingNewInput) {
                acknowledgeCooldownFinished()
            }
        }
        previousSearchTermRef.current = debouncedSearchTerm
    }, [debouncedSearchTerm, awaitingNewInput, acknowledgeCooldownFinished])

    const shouldEnable =
        !!trimmedSearchTerm &&
        trimmedSearchTerm.length >= 1 &&
        !isCooldownActive &&
        !awaitingNewInput

    const apiPage = useApiPageSearchParams()

    const query = useQuery<SearchResponse, ApiError>({
        queryKey: [
            'navigation-search',
            {
                searchTerm: debouncedSearchTerm.toLowerCase(),
                pageNumber,
                typeFilter,
                apiPage,
            },
        ],
        queryFn: async ({ signal }) => {
            // Don't create span for empty searches
            if (!debouncedSearchTerm || debouncedSearchTerm.length < 1) {
                return SearchResponse.parse({
                    results: [],
                    totalResults: 0,
                })
            }

            const fetchResults = async () => {
                const params = new URLSearchParams({
                    q: debouncedSearchTerm,
                    page: pageNumber.toString(),
                    ...apiPage,
                })

                // Only add type filter if not 'all'
                if (typeFilter !== 'all') {
                    params.set('type', typeFilter)
                }

                const response = await fetch(
                    `${config.apiBasePath}/v1/navigation-search?` +
                        params.toString(),
                    { signal }
                )
                if (!response.ok) {
                    throw await createApiErrorFromResponse(response)
                }
                return SearchResponse.parse(await response.json())
            }

            const searchKey = JSON.stringify([
                debouncedSearchTerm.toLowerCase(),
                pageNumber,
                typeFilter,
                apiPage,
            ])
            if (searchKey === lastTracedSearchKey) {
                return withRetries(fetchResults, signal)
            }

            return traceSpan('navigation_search', async (span) => {
                // Track Navigation Search query (even if backend response is cached by CloudFront)
                span.setAttribute(
                    ATTR_NAVIGATION_SEARCH_QUERY,
                    debouncedSearchTerm
                )
                span.setAttribute('navigation_search.page', pageNumber)

                const searchResponse = await withRetries(fetchResults, signal)

                // Add result metrics to span
                span.setAttribute(
                    ATTR_NAVIGATION_SEARCH_RESULTS_TOTAL,
                    searchResponse.totalResults
                )
                span.setAttribute(
                    'navigation_search.results.count',
                    searchResponse.results.length
                )
                span.setAttribute(
                    'navigation_search.page.count',
                    searchResponse.pageCount
                )

                // Track zero results for quality analysis
                if (searchResponse.totalResults === 0) {
                    logInfo('navigation_search_zero_results', {
                        [ATTR_NAVIGATION_SEARCH_QUERY]: debouncedSearchTerm,
                        [ATTR_NAVIGATION_SEARCH_QUERY_LENGTH]:
                            debouncedSearchTerm.length,
                        [ATTR_NAVIGATION_SEARCH_RESULTS_TOTAL]: 0,
                    })
                }

                lastTracedSearchKey = searchKey
                return searchResponse
            })
        },
        enabled: shouldEnable,
        refetchOnWindowFocus: false,
        // A tab that wakes up or changes network would otherwise re-run the last search with nobody there.
        refetchOnReconnect: false,
        refetchOnMount: !isCooldownActive,
        placeholderData: keepPreviousData,
        staleTime: 1000 * 60 * 5, // 5 minutes
        // Retries run inside the single span, see withRetries.
        retry: false,
    })

    const cancelQuery = useCallback(() => {
        queryClient.cancelQueries({
            queryKey: [
                'navigation-search',
                {
                    searchTerm: debouncedSearchTerm.toLowerCase(),
                    pageNumber,
                    typeFilter,
                    apiPage,
                },
            ],
        })
    }, [queryClient, debouncedSearchTerm, pageNumber, typeFilter, apiPage])

    // Track errors for observability
    useEffect(() => {
        if (query.error && isApiError(query.error)) {
            if (isRateLimitError(query.error)) {
                logWarn('navigation_search_rate_limited', {
                    [ATTR_NAVIGATION_SEARCH_QUERY]: debouncedSearchTerm,
                    [ATTR_NAVIGATION_SEARCH_RETRY_AFTER]:
                        query.error.retryAfter ?? 0,
                })
            } else {
                logWarn('navigation_search_error', {
                    [ATTR_NAVIGATION_SEARCH_QUERY]: debouncedSearchTerm,
                    [ATTR_ERROR_TYPE]: `${query.error.statusCode}`,
                    'error.message': query.error.message,
                })
            }
        } else if (query.error) {
            const err = query.error as Error
            logError('navigation_search_parse_error', {
                [ATTR_NAVIGATION_SEARCH_QUERY]: debouncedSearchTerm,
                [ATTR_ERROR_TYPE]: err.name,
                'error.message': err.message,
            })
            console.error(
                '[navigation-search] failed to parse search response',
                err
            )
        }
    }, [query.error, debouncedSearchTerm])

    return {
        ...query,
        cancelQuery,
    }
}
