// Whoever knows the key can replace the feedback, so it goes in the request body and never in the URL.
const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i

// The key of a stored draft. A draft saved before keys existed has none and stays that way: its first
// write was made under the id alone.
export const storedFeedbackKey = (value: unknown): string | undefined =>
    typeof value === 'string' && uuid.test(value) ? value : undefined
