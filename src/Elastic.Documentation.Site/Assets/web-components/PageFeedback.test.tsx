import { config } from '../config'
import { PageFeedback } from './PageFeedback'
import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import * as React from 'react'

const feedbackId = '00000000-0000-4000-8000-000000000001'
const feedbackKey = '00000000-0000-4000-8000-000000000002'
const successfulResponse = { ok: true, status: 204 } as Response
const failedResponse = { ok: false, status: 503 } as Response

describe('PageFeedback', () => {
    beforeEach(() => {
        sessionStorage.clear()
        vi.spyOn(crypto, 'randomUUID')
            .mockReturnValueOnce(feedbackId)
            .mockReturnValue(feedbackKey)
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue(successfulResponse))
    })

    afterEach(() => {
        sessionStorage.clear()
    })

    it('records a positive reaction after the debounce and shows positive reasons', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'Yes, this page was helpful',
            })
        )

        await waitFor(() =>
            expect(global.fetch).toHaveBeenCalledWith(
                `/docs/_api/v1/page-feedback/${feedbackId}`,
                expect.objectContaining({
                    method: 'PUT',
                    body: JSON.stringify({
                        pageUrl: '/docs/test-page',
                        pageTitle: 'Test page',
                        reaction: 'thumbsUp',
                        feedbackKey,
                    }),
                })
            )
        )
        expect(
            screen.getByRole('group', { name: 'What did you like?' })
        ).toBeInTheDocument()
        expect(
            screen.getByRole('checkbox', { name: /Solved my problem/ })
        ).toHaveFocus()
        expect(
            screen.queryByRole('checkbox', { name: /Technically incorrect/ })
        ).not.toBeInTheDocument()
        expect(screen.getByRole('button', { name: 'Submit' })).toBeDisabled()
    })

    it('shows negative reasons after a negative reaction', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )

        expect(
            screen.getByRole('group', { name: 'What went wrong?' })
        ).toBeInTheDocument()
        expect(
            screen.getByRole('checkbox', {
                name: /Couldn't find what I needed/,
            })
        ).toBeInTheDocument()
        expect(
            screen.getByRole('checkbox', { name: /Out of date/ })
        ).toBeInTheDocument()
        expect(
            screen.queryByRole('checkbox', { name: /Solved my problem/ })
        ).not.toBeInTheDocument()
    })

    it('shows positive findability option after a positive reaction', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', { name: 'Yes, this page was helpful' })
        )

        expect(
            screen.getByRole('checkbox', { name: /Easy to find/ })
        ).toBeInTheDocument()
        expect(
            screen.queryByRole('checkbox', { name: /Out of date/ })
        ).not.toBeInTheDocument()
    })

    it('debounces reaction changes and records the latest choice', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        const yes = screen.getByRole('button', {
            name: 'Yes, this page was helpful',
        })
        const no = screen.getByRole('button', {
            name: 'No, this page was not helpful',
        })

        await user.click(yes)
        await user.click(screen.getByRole('checkbox', { name: /Accurate/ }))
        await user.click(no)

        expect(yes).toHaveAttribute('aria-pressed', 'false')
        expect(no).toHaveAttribute('aria-pressed', 'true')
        expect(
            screen.getByRole('group', { name: 'What went wrong?' })
        ).toBeInTheDocument()
        expect(
            screen.queryByRole('checkbox', { name: /Accurate/ })
        ).not.toBeInTheDocument()
        await waitFor(() => {
            expect(global.fetch).toHaveBeenCalledTimes(1)
            expect(global.fetch).toHaveBeenLastCalledWith(
                `/docs/_api/v1/page-feedback/${feedbackId}`,
                expect.objectContaining({
                    body: expect.stringContaining('"reaction":"thumbsDown"'),
                })
            )
        })
    })

    it('does not retry a failed immediate reaction', async () => {
        const user = userEvent.setup()
        vi.mocked(global.fetch).mockResolvedValueOnce(failedResponse)
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'Yes, this page was helpful',
            })
        )

        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        expect(
            screen.queryByText("We couldn't save your feedback.")
        ).not.toBeInTheDocument()
    })

    it('allows selecting multiple reasons and submits them all', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )

        await user.click(
            screen.getByRole('checkbox', { name: /Technically incorrect/ })
        )
        await user.click(screen.getByRole('checkbox', { name: /Out of date/ }))
        expect(
            screen.getByRole('button', { name: 'Submit' })
        ).not.toBeDisabled()
        await user.click(screen.getByRole('button', { name: 'Submit' }))

        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        expect(global.fetch).toHaveBeenLastCalledWith(
            `/docs/_api/v1/page-feedback/${feedbackId}`,
            expect.objectContaining({
                body: JSON.stringify({
                    pageUrl: '/docs/test-page',
                    pageTitle: 'Test page',
                    reaction: 'thumbsDown',
                    reasons: ['inaccurate', 'outOfDate'],
                    reasonSetVersion: 2,
                    feedbackKey,
                }),
            })
        )
        expect(
            await screen.findByText('Thank you for your feedback.')
        ).toBeInTheDocument()
    })

    it('submits a single reason without a comment', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )
        await user.click(
            screen.getByRole('checkbox', {
                name: /Couldn't find what I needed/,
            })
        )
        expect(
            screen.getByRole('textbox', { name: 'Tell us more (optional)' })
        ).toHaveAttribute('maxlength', '2000')
        await user.click(screen.getByRole('button', { name: 'Submit' }))

        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        expect(global.fetch).toHaveBeenLastCalledWith(
            `/docs/_api/v1/page-feedback/${feedbackId}`,
            expect.objectContaining({
                body: JSON.stringify({
                    pageUrl: '/docs/test-page',
                    pageTitle: 'Test page',
                    reaction: 'thumbsDown',
                    reasons: ['missingInformation'],
                    reasonSetVersion: 2,
                    feedbackKey,
                }),
            })
        )
        expect(
            await screen.findByText('Thank you for your feedback.')
        ).toBeInTheDocument()
    })

    it('shows a single shared comment field once the reaction is selected', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        expect(
            screen.queryByRole('textbox', { name: 'Tell us more (optional)' })
        ).not.toBeInTheDocument()

        await user.click(
            screen.getByRole('button', { name: 'Yes, this page was helpful' })
        )

        const textarea = screen.getByRole('textbox', {
            name: 'Tell us more (optional)',
        })
        expect(textarea).toBeInTheDocument()

        await user.click(screen.getByRole('checkbox', { name: /Accurate/ }))
        await user.click(
            screen.getByRole('checkbox', { name: /Helpful examples/ })
        )
        expect(screen.getAllByRole('checkbox', { checked: true })).toHaveLength(
            2
        )
        expect(textarea).toBeInTheDocument()
        expect(
            screen.getAllByRole('textbox', { name: 'Tell us more (optional)' })
        ).toHaveLength(1)
    })

    it('describes Another reason differently for each reaction', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', { name: 'Yes, this page was helpful' })
        )
        expect(
            screen.getByRole('checkbox', { name: /Another reason/ })
        ).toHaveAccessibleName(
            /^Another reason\s*Something else helped\. Tell us more below\.$/
        )

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )
        expect(
            screen.getByRole('checkbox', { name: /Another reason/ })
        ).toHaveAccessibleName(
            /^Another reason\s*Something else went wrong\. Tell us more below\.$/
        )
    })

    it('shows a visible label above the comment field', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )

        const label = screen.getByText('Tell us more (optional)', {
            selector: 'label',
        })
        expect(label).toHaveClass('page-feedback__comment-label')
        expect(label).not.toHaveClass('sr-only')
        expect(
            screen.getByRole('textbox', { name: 'Tell us more (optional)' })
        ).not.toHaveAttribute('placeholder')
    })

    it('retains the comment when switching between reactions', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', { name: 'Yes, this page was helpful' })
        )
        await user.type(
            screen.getByRole('textbox', { name: 'Tell us more (optional)' }),
            'Great page.'
        )

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )

        expect(
            screen.getByRole('textbox', { name: 'Tell us more (optional)' })
        ).toHaveValue('Great page.')
    })

    it('clears reasons that are invalid for the new reaction when switching', async () => {
        const user = userEvent.setup()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', { name: 'Yes, this page was helpful' })
        )
        await user.click(screen.getByRole('checkbox', { name: /Accurate/ }))
        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )

        expect(
            screen.queryByRole('checkbox', { checked: true })
        ).not.toBeInTheDocument()
        expect(screen.getByRole('button', { name: 'Submit' })).toBeDisabled()
    })

    it('waits for an in-flight reaction save before storing richer feedback', async () => {
        const user = userEvent.setup()
        let resolveInitialSave: (response: Response) => void = () => {}
        const initialSave = new Promise<Response>((resolve) => {
            resolveInitialSave = resolve
        })
        vi.mocked(global.fetch)
            .mockReturnValueOnce(initialSave)
            .mockResolvedValueOnce(successfulResponse)
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'Yes, this page was helpful',
            })
        )
        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        await user.click(screen.getByRole('checkbox', { name: /Accurate/ }))
        await user.click(screen.getByRole('button', { name: 'Submit' }))

        expect(global.fetch).toHaveBeenCalledTimes(1)
        await act(async () => resolveInitialSave(successfulResponse))
        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(2))
        expect(global.fetch).toHaveBeenLastCalledWith(
            `/docs/_api/v1/page-feedback/${feedbackId}`,
            expect.objectContaining({
                body: expect.stringContaining('"reasons":["accurate"]'),
            })
        )
    })

    it('preserves selected reasons and comment when submission is retried', async () => {
        const user = userEvent.setup()
        vi.mocked(global.fetch)
            .mockResolvedValueOnce(successfulResponse)
            .mockResolvedValueOnce(failedResponse)
            .mockResolvedValueOnce(successfulResponse)
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )
        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        const reason = screen.getByRole('checkbox', {
            name: /Code sample errors/,
        })
        await user.click(reason)
        const commentField = screen.getByRole('textbox', {
            name: 'Tell us more (optional)',
        })
        await user.type(commentField, 'The Python example fails.')
        await user.click(screen.getByRole('button', { name: 'Submit' }))

        expect(
            await screen.findByText("We couldn't save your feedback.")
        ).toBeInTheDocument()
        expect(reason).toBeChecked()
        expect(commentField).toHaveValue('The Python example fails.')

        await user.click(screen.getByRole('button', { name: 'Try again' }))

        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(3))
        expect(
            await screen.findByText('Thank you for your feedback.')
        ).toBeInTheDocument()
    })

    it('restores reasons and comment from draft after remount and clears on submit', async () => {
        const user = userEvent.setup()
        const { unmount } = render(
            <PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />
        )

        await user.click(
            screen.getByRole('button', {
                name: 'Yes, this page was helpful',
            })
        )
        await user.click(screen.getByRole('checkbox', { name: /Accurate/ }))
        await user.click(
            screen.getByRole('checkbox', { name: /Helpful examples/ })
        )
        await user.type(
            screen.getByRole('textbox', { name: 'Tell us more (optional)' }),
            'Great content.'
        )
        await waitFor(() =>
            expect(
                sessionStorage.getItem('docs-page-feedback:/docs/test-page')
            ).toContain('Great content.')
        )

        unmount()
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        expect(
            screen.getByRole('button', { name: 'Yes, this page was helpful' })
        ).toHaveAttribute('aria-pressed', 'true')
        expect(screen.getByRole('checkbox', { name: /Accurate/ })).toBeChecked()
        expect(
            screen.getByRole('checkbox', { name: /Helpful examples/ })
        ).toBeChecked()
        expect(
            screen.getByRole('textbox', { name: 'Tell us more (optional)' })
        ).toHaveValue('Great content.')

        await user.click(screen.getByRole('button', { name: 'Submit' }))

        expect(
            await screen.findByText('Thank you for your feedback.')
        ).toBeInTheDocument()
        expect(
            sessionStorage.getItem('docs-page-feedback:/docs/test-page')
        ).toBeNull()
    })

    it('keeps stored reason values on API pages and uses API copy', async () => {
        const user = userEvent.setup()
        render(
            <PageFeedback
                pageUrl="/api/elasticsearch/search"
                pageTitle="Search"
                surface="api"
            />
        )

        await user.click(
            screen.getByRole('button', {
                name: 'No, this page was not helpful',
            })
        )
        expect(
            screen.getByText(
                'Missing a parameter, field, status, or auth detail.'
            )
        ).toBeInTheDocument()
        await user.click(
            screen.getByRole('checkbox', { name: /Example errors/ })
        )
        await user.click(screen.getByRole('button', { name: 'Submit' }))

        await waitFor(() =>
            expect(global.fetch).toHaveBeenLastCalledWith(
                `/docs/_api/v1/page-feedback/${feedbackId}`,
                expect.objectContaining({
                    body: expect.stringContaining(
                        '"reasons":["codeSampleErrors"]'
                    ),
                })
            )
        )
    })

    it('sends no key for a draft saved before keys existed', async () => {
        const user = userEvent.setup()
        sessionStorage.setItem(
            'docs-page-feedback:/docs/test-page',
            JSON.stringify({
                feedbackId: 'saved-id',
                reaction: 'thumbsUp',
                reasons: ['accurate'],
                comment: '',
            })
        )
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(screen.getByRole('button', { name: 'Submit' }))

        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        const [url, init] = vi.mocked(global.fetch).mock.calls[0]
        expect(url).toBe('/docs/_api/v1/page-feedback/saved-id')
        expect(JSON.parse(init!.body as string)).not.toHaveProperty(
            'feedbackKey'
        )
    })

    it('keeps the key of a restored draft', async () => {
        const user = userEvent.setup()
        const savedKey = '00000000-0000-4000-8000-000000000009'
        sessionStorage.setItem(
            'docs-page-feedback:/docs/test-page',
            JSON.stringify({
                feedbackId: 'saved-id',
                feedbackKey: savedKey,
                reaction: 'thumbsUp',
                reasons: ['accurate'],
                comment: '',
            })
        )
        render(<PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />)

        await user.click(screen.getByRole('button', { name: 'Submit' }))

        await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        const [url, init] = vi.mocked(global.fetch).mock.calls[0]
        expect(url).toBe('/docs/_api/v1/page-feedback/saved-id')
        expect(JSON.parse(init!.body as string).feedbackKey).toBe(savedKey)
    })

    describe('AWS WAF token', () => {
        const sdkUrl = 'https://waf.example/jsapi.js'

        const renderAndReact = async (
            user = userEvent.setup()
        ): Promise<ReturnType<typeof userEvent.setup>> => {
            render(
                <PageFeedback pageUrl="/docs/test-page" pageTitle="Test page" />
            )
            await user.click(
                screen.getByRole('button', {
                    name: 'Yes, this page was helpful',
                })
            )
            return user
        }

        afterEach(() => {
            vi.useRealTimers()
            delete config.wafIntegrationUrl
            delete window.AwsWafIntegration
        })

        it('sends the PUT through AwsWafIntegration.fetch once the SDK is ready', async () => {
            config.wafIntegrationUrl = sdkUrl
            const wafFetch = vi.fn().mockResolvedValue(successfulResponse)

            await renderAndReact()
            window.AwsWafIntegration = {
                fetch: wafFetch,
                getToken: vi.fn().mockResolvedValue('token'),
            }

            await waitFor(() =>
                expect(wafFetch).toHaveBeenCalledWith(
                    `/docs/_api/v1/page-feedback/${feedbackId}`,
                    expect.objectContaining({
                        method: 'PUT',
                        credentials: 'same-origin',
                        body: JSON.stringify({
                            pageUrl: '/docs/test-page',
                            pageTitle: 'Test page',
                            reaction: 'thumbsUp',
                            feedbackKey,
                        }),
                    })
                )
            )
            expect(global.fetch).not.toHaveBeenCalled()
        })

        it('uses plain fetch when no SDK URL is configured', async () => {
            await renderAndReact()

            await waitFor(() => expect(global.fetch).toHaveBeenCalledTimes(1))
        })

        it('shows the error state and sends nothing when the SDK never appears', async () => {
            vi.useFakeTimers({ shouldAdvanceTime: true })
            config.wafIntegrationUrl = sdkUrl

            const user = await renderAndReact(
                userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
            )
            await user.click(screen.getByRole('checkbox', { name: /Accurate/ }))
            await user.click(screen.getByRole('button', { name: 'Submit' }))
            await act(() => vi.advanceTimersByTimeAsync(5000))

            expect(await screen.findByRole('alert')).toBeInTheDocument()
            expect(global.fetch).not.toHaveBeenCalled()
        })
    })
})
