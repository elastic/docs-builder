import { mergeHTMLPlugin } from './hljs-merge-html-plugin'
import type { LanguageFn } from 'highlight.js'
import hljs from 'highlight.js/lib/core'

// highlight.js language modules and the esql plugin default-export the LanguageFn.
// A bundler's dynamic import() can resolve to the module's exports directly (the function),
// whereas test runners (test runners) wrap it as a namespace with a
// `default`. Normalize both so registerLanguage always receives the function.
export function toLanguageFn(mod: unknown): LanguageFn {
    const m = mod as { default?: LanguageFn }
    return (typeof mod === 'function' ? mod : m.default) as LanguageFn
}

const CODE_BLOCK_SELECTOR = 'pre code:not([data-highlighted])'

let allLanguagesReady: Promise<void> | null = null

function ensureHighlightReady(): Promise<void> {
    if (allLanguagesReady) return allLanguagesReady

    allLanguagesReady = import('./hljs-languages').then(({ languages }) => {
        for (const [name, languageFn] of Object.entries(languages)) {
            hljs.registerLanguage(name, languageFn)
        }
        hljs.registerAliases(['sh'], { languageName: 'shell' })
        hljs.registerAliases(['fish'], { languageName: 'bash' })
        hljs.registerAliases(['batch'], { languageName: 'dos' })
    })

    return allLanguagesReady
}

/** Starts loading the languages early; pages with code call this before the first init step runs. */
export function preloadHighlight(): void {
    void ensureHighlightReady()
}

export async function highlightCodeBlocks(root: ParentNode): Promise<void> {
    const blocks = root.querySelectorAll<HTMLElement>(CODE_BLOCK_SELECTOR)
    if (blocks.length === 0) return

    await ensureHighlightReady()

    for (const block of blocks) {
        if (!block.dataset.highlighted) hljs.highlightElement(block)
    }
}

export async function initHighlight(): Promise<void> {
    const roots = document.querySelectorAll(
        '#markdown-content, #api-examples-panel, [data-highlight]'
    )
    for (const root of roots) await highlightCodeBlocks(root)
}

hljs.registerLanguage('apiheader', function () {
    return {
        case_insensitive: true, // language is case-insensitive
        keywords: 'GET POST PUT DELETE HEAD OPTIONS PATCH',
        contains: [
            hljs.HASH_COMMENT_MODE,
            {
                className: 'subst', // (pathname: path1/path2/dothis) color #ab5656
                begin: /(?<=(?:\/|GET |POST |PUT |DELETE |HEAD |OPTIONS |PATH))[^?\n\r/]+/,
            },
        ],
    }
})

const decimalDigits = '[0-9](_?[0-9])*'
const frac = `\\.(${decimalDigits})`
const decimalInteger = `0|[1-9](_?[0-9])*|0[0-7]*[89][0-9]*`
const NUMBER = {
    className: 'number',
    variants: [
        { begin: `\\b(${decimalInteger})\\b((${frac})\\b|\\.)?|(${frac})\\b` },
        { begin: `\\b(0|[1-9](_?[0-9])*)n\\b` },
        { begin: '\\b0[xX][0-9a-fA-F](_?[0-9a-fA-F])*n?\\b' },
        { begin: '\\b0[bB][0-1](_?[0-1])*n?\\b' },
        { begin: '\\b0[oO][0-7](_?[0-7])*n?\\b' },
        { begin: '\\b0[0-7]+n?\\b' },
    ],
    relevance: 0,
}

hljs.registerLanguage('eql', function () {
    return {
        case_insensitive: true, // language is case-insensitive
        keywords: {
            keyword: 'where sequence sample untill and or not in in~',
            literal: ['false', 'true', 'null'],
            subst: 'add between cidrMatch concat divide endsWith indexOf length modulo multiply number startsWith string stringContains substring subtract',
        },
        contains: [
            hljs.QUOTE_STRING_MODE,
            hljs.C_LINE_COMMENT_MODE,
            {
                scope: 'operator', // (pathname: path1/path2/dothis) color #ab5656
                match: /(?:<|<=|==|:|!=|>=|>|like~?|regex~?)/,
            },
            {
                scope: 'punctuation', // (pathname: path1/path2/dothis) color #ab5656
                match: /(?:!?\[|\]|\|)/,
            },
            NUMBER,
        ],
    }
})

hljs.registerLanguage('painless', function () {
    return {
        case_insensitive: true, // language is case-insensitive
        keywords: {
            keyword: 'where sequence sample untill and or not in in~',
            literal: ['false', 'true', 'null'],
            subst: 'add between cidrMatch concat divide endsWith indexOf length modulo multiply number startsWith string stringContains substring subtract',
        },
        contains: [
            hljs.QUOTE_STRING_MODE,
            hljs.C_LINE_COMMENT_MODE,
            {
                scope: 'operator', // (pathname: path1/path2/dothis) color #ab5656
                match: /(?:<|<=|==|:|!=|>=|>|like~?|regex~?)/,
            },
            {
                scope: 'punctuation', // (pathname: path1/path2/dothis) color #ab5656
                match: /(?:!?\[|\]|\|)/,
            },
            NUMBER,
        ],
    }
})

hljs.registerLanguage('kuery', function () {
    return {
        case_insensitive: true,
        keywords: {
            keyword: 'and or not',
            literal: ['true', 'false', 'null'],
        },
        contains: [
            // Backslash escapes outside quotes: special characters and the
            // keywords and/or/not. Listed first so they win over the operator
            // and keyword rules below.
            {
                scope: 'symbol',
                match: /\\(?:[\\():<>"*{}]|(?:and|or|not)\b)/,
            },
            // Field names (may start with @, contain * or escapes) followed by : or range operators
            {
                scope: 'variable',
                match: /(?:[@a-zA-Z_*]|\\.)(?:[\w.@*-]|\\.)*(?=\s*(?::|<=|>=|<|>))/,
            },
            // Quoted strings
            {
                scope: 'string',
                begin: /"/,
                end: /"/,
                contains: [
                    {
                        scope: 'char.escape',
                        match: /\\[\\"\t\r\n]|\\u[0-9a-fA-F]{4}/,
                    },
                ],
            },
            // Range and match operators
            {
                scope: 'operator',
                match: /<=|>=|<|>|:/,
            },
            // Wildcards
            {
                scope: 'operator',
                match: /\*/,
            },
            // Parentheses and braces (grouping / nested queries)
            {
                scope: 'punctuation',
                match: /[(){}]/,
            },
            NUMBER,
        ],
    }
})
hljs.registerAliases(['kql'], { languageName: 'kuery' })

// Elasticsearch Console samples: METHOD path + optional JSON body
hljs.registerLanguage('console', function () {
    return {
        name: 'console',
        aliases: ['es-console'],
        contains: [
            {
                // `starts` so the path is highlighted after the method, rather than inside a
                // rule whose `begin` has already consumed it.
                className: 'keyword',
                begin: /^(?:GET|POST|PUT|DELETE|HEAD|OPTIONS|PATCH)\b/,
                starts: {
                    end: /$/,
                    contains: [{ className: 'string', begin: /\S+/ }],
                },
            },
            {
                begin: /\{/,
                // No `$`: highlight.js compiles regexes as multiline, so it would end the
                // body after its first line. It runs to the next request or the end of the sample.
                end: /(?=\n(?:GET|POST|PUT|DELETE|HEAD|OPTIONS|PATCH)\b)/,
                subLanguage: 'json',
                relevance: 0,
            },
        ],
    }
})

// cURL samples: command, flags, HTTP methods, strings, line continuations
hljs.registerLanguage('curl', function () {
    const variable = {
        className: 'variable',
        begin: /\$(?:\{[^}\s"']*\}|[A-Za-z_]\w*)/,
    }
    return {
        name: 'curl',
        contains: [
            {
                className: 'built_in',
                begin: /\bcurl\b/,
            },
            {
                className: 'params',
                begin: /--?[A-Za-z][\w-]*/,
            },
            {
                className: 'keyword',
                begin: /\b(?:GET|POST|PUT|DELETE|HEAD|OPTIONS|PATCH)\b/,
            },
            {
                className: 'symbol',
                begin: /\\$/,
            },
            {
                className: 'string',
                begin: /"/,
                end: /"/,
                contains: [{ begin: /\\./ }, variable],
                relevance: 0,
            },
            {
                // JSON request body, highlighted as JSON between the quotes
                begin: /'(?=\s*[{[])/,
                end: /'/,
                subLanguage: 'json',
                excludeBegin: true,
                excludeEnd: true,
                relevance: 0,
            },
            {
                className: 'string',
                begin: /'/,
                end: /'/,
                contains: [{ begin: /\\./ }],
                relevance: 0,
            },
            variable,
        ],
    }
})

hljs.addPlugin(mergeHTMLPlugin)

// The unescaped HTML warning is caused by the mergeHTMLPlugin which we are using
// for code callouts
hljs.configure({ ignoreUnescapedHTML: true })

// Export the configured hljs instance for reuse
export { hljs }
