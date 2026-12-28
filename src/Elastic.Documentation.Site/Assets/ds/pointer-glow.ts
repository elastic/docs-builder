// The glow that follows the pointer over a card or a row. An element that carries data-glow gets --mx and --my, the pointer's position
// inside it, and the CSS draws the light there. One listener on the document serves every such element, including ones a navigation
// brings in. Touch has no hover and reduced motion asks for a still page, so neither moves the light.

const reducedMotion = () =>
    document.documentElement.dataset.motion === 'reduce' ||
    (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false)

export function moveGlow(event: PointerEvent) {
    if (event.pointerType === 'touch' || reducedMotion()) return
    if (!(event.target instanceof Element)) return
    const element = event.target.closest<HTMLElement>('[data-glow]')
    if (!element) return
    const box = element.getBoundingClientRect()
    element.style.setProperty('--mx', `${event.clientX - box.left}px`)
    element.style.setProperty('--my', `${event.clientY - box.top}px`)
}

let bound = false

export function bindPointerGlow() {
    if (bound) return
    bound = true
    document.addEventListener('pointermove', moveGlow, { passive: true })
}
