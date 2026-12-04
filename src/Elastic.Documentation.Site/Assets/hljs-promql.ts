import type { LanguageFn } from 'highlight.js'

const promql: LanguageFn = (hljs) => {
    const strings = [
        hljs.QUOTE_STRING_MODE,
        hljs.APOS_STRING_MODE,
        { scope: 'string', begin: /`/, end: /`/ },
    ]
    const labels = [
        ...strings,
        hljs.HASH_COMMENT_MODE,
        { scope: 'attr', match: /[a-z_]\w*/i },
    ]
    const numbers = [
        { scope: 'number', match: /\b(?:\d+(?:ms|[smhdwy]))+\b/ },
        hljs.C_NUMBER_MODE,
    ]

    return {
        name: 'PromQL',
        disableAutodetect: true,
        case_insensitive: true,
        contains: [
            hljs.HASH_COMMENT_MODE,
            ...strings,
            { begin: /\{/, end: /\}/, contains: labels },
            {
                begin: [
                    /\b(?:by|without|on|ignoring|group_left|group_right)\b/,
                    /\s*\(/,
                ],
                beginScope: { 1: 'keyword' },
                end: /\)/,
                contains: labels,
            },
            {
                begin: /\[/,
                end: /\]/,
                contains: [...numbers, hljs.HASH_COMMENT_MODE],
            },
            {
                scope: 'keyword',
                match: /\b(?:and|or|unless|atan2|bool|offset|group_left|group_right)(?![\w:])/,
            },
            { scope: 'literal', match: /\b(?:inf|nan)(?![\w:])/ },
            {
                scope: 'title.function',
                match: /[a-z_]\w*(?=\s*\(|\s+(?:by|without)\s*\()/,
            },
            ...numbers,
            // Consume the whole metric name, including recording-rule names such as job:by:rate.
            { match: /[a-z_:][\w:]*/ },
        ],
    }
}

export default promql
