import { moveGlow } from './pointer-glow'

const move = (target: Element, init: Partial<PointerEvent> = {}) => {
    const event = new MouseEvent('pointermove', {
        bubbles: true,
        clientX: 130,
        clientY: 70,
    }) as MouseEvent & { pointerType: string }
    event.pointerType = init.pointerType ?? 'mouse'
    Object.defineProperty(event, 'target', { value: target })
    moveGlow(event as unknown as PointerEvent)
}

describe('pointer glow', () => {
    let card: HTMLElement

    beforeEach(() => {
        document.documentElement.removeAttribute('data-motion')
        document.body.innerHTML =
            '<a data-glow href="#"><span id="inner">Card</span></a><a id="plain" href="#">Plain</a>'
        card = document.querySelector<HTMLElement>('[data-glow]')!
        card.getBoundingClientRect = () =>
            ({ left: 100, top: 50, width: 300, height: 120 }) as DOMRect
    })

    it('sets --mx and --my relative to the element under the pointer', () => {
        move(document.getElementById('inner')!)

        expect(card.style.getPropertyValue('--mx')).toBe('30px')
        expect(card.style.getPropertyValue('--my')).toBe('20px')
    })

    it('ignores elements without data-glow', () => {
        move(document.getElementById('plain')!)

        expect(card.style.getPropertyValue('--mx')).toBe('')
    })

    it('ignores touch', () => {
        move(card, { pointerType: 'touch' })

        expect(card.style.getPropertyValue('--mx')).toBe('')
    })

    it('stays still when the page asks for reduced motion', () => {
        document.documentElement.dataset.motion = 'reduce'
        move(card)

        expect(card.style.getPropertyValue('--mx')).toBe('')
    })
})
