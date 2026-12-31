import { initTabGlides } from './tab-glide'

function size(el: HTMLElement, left: number, width: number) {
    Object.defineProperty(el, 'offsetLeft', { value: left, configurable: true })
    Object.defineProperty(el, 'offsetTop', { value: 4, configurable: true })
    Object.defineProperty(el, 'offsetWidth', {
        value: width,
        configurable: true,
    })
    Object.defineProperty(el, 'offsetHeight', { value: 30, configurable: true })
}

describe('tab glide', () => {
    let set: HTMLElement
    let labels: HTMLElement[]

    beforeEach(() => {
        document.body.innerHTML = `
<div class="tab-set">
  <input class="tab-set__input" type="radio" name="t" id="a" checked><label class="tab-set__tab" for="a">A</label><div class="tab-set__panel"></div>
  <input class="tab-set__input" type="radio" name="t" id="b"><label class="tab-set__tab" for="b">B</label><div class="tab-set__panel"></div>
</div>`
        set = document.querySelector<HTMLElement>('.tab-set')!
        labels = Array.from(set.querySelectorAll<HTMLElement>('label'))
        size(labels[0], 4, 40)
        size(labels[1], 48, 60)
        initTabGlides()
    })

    it('places the pill under the checked tab', () => {
        expect(set.style.getPropertyValue('--glide-x')).toBe('4px')
        expect(set.style.getPropertyValue('--glide-w')).toBe('40px')
    })

    it('moves the pill when another tab is chosen', () => {
        const second = document.getElementById('b') as HTMLInputElement
        second.checked = true
        second.dispatchEvent(new Event('change', { bubbles: true }))

        expect(set.style.getPropertyValue('--glide-x')).toBe('48px')
        expect(set.style.getPropertyValue('--glide-w')).toBe('60px')
    })

    it('animates only a choice the reader makes', () => {
        expect(set.dataset.glide).toBe('ready')
        const second = document.getElementById('b') as HTMLInputElement
        second.checked = true
        second.dispatchEvent(new Event('change', { bubbles: true }))

        expect(set.dataset.glide).toBe('moving')
    })

    it('leaves a set without a size unplaced', () => {
        size(labels[0], 0, 0)
        const second = document.getElementById('a') as HTMLInputElement
        second.dispatchEvent(new Event('change', { bubbles: true }))

        expect(set.dataset.glide).toBeUndefined()
    })
})
