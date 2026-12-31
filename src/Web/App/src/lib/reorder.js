// Changes the order of a list by dragging, or with Alt and an arrow. Items that can be moved have the attribute data-sort.
import { tick } from 'svelte';

const EDGE = 40; // pixels at the ends of the scrolled panel, where it scrolls

// Where an item dropped at "y" goes. "middles" are the middles of all items from the top.
export function findPlace(middles, from, y) {
  return middles.filter((middle, index) => index !== from && middle < y).length;
}

// An attachment for the list. "move" gets the old and the new index among the items that can be moved.
export const reorder = move => list => {
  let drag; // { item, from, y, started, to }
  const items = () => [...list.querySelectorAll('[data-sort]')];

  function show(y) {
    const all = items();
    drag.to = findPlace(all.map(item => { const box = item.getBoundingClientRect(); return box.top + box.height / 2; }), drag.from, y);
    all.forEach((item, index) => {
      if (index === drag.to && drag.to !== drag.from) item.dataset.drop = drag.to < drag.from ? 'before' : 'after';
      else delete item.dataset.drop;
    });
  }

  function stop() {
    if (!drag) return;
    delete drag.item.dataset.dragging;
    for (const item of items()) delete item.dataset.drop;
    drag = undefined;
  }

  function down(event) {
    stop();
    const item = event.target.closest('[data-sort]');
    // Fingers scroll the list, so they drag only by the handle.
    if (!item || event.button !== 0 || event.target.closest('wa-dropdown') || (event.pointerType !== 'mouse' && !event.target.closest('[data-handle]'))) return;
    const [first, second] = items();
    if (!second || first.offsetTop === second.offsetTop) return; // side by side in a narrow window
    drag = { item, from: items().indexOf(item), y: event.clientY, started: false };
  }

  function pointerMove(event) {
    if (!drag) return;
    if (!event.buttons) return stop(); // It was released outside of the list.
    if (!drag.started) {
      if (Math.abs(event.clientY - drag.y) < 5) return;
      drag.started = true;
      drag.item.dataset.dragging = '';
      list.setPointerCapture(event.pointerId);
    }
    const panel = list.closest('.rail');
    if (panel) {
      const { top, bottom } = panel.getBoundingClientRect();
      if (event.clientY < top + EDGE) panel.scrollBy(0, -10);
      else if (event.clientY > bottom - EDGE) panel.scrollBy(0, 10);
    }
    show(event.clientY);
  }

  function up() {
    if (!drag) return;
    const { from, to, started } = drag;
    stop();
    if (!started) return;
    // The click that follows would choose what was dragged.
    const ignore = event => event.stopPropagation();
    list.addEventListener('click', ignore, { capture: true, once: true });
    setTimeout(() => list.removeEventListener('click', ignore, { capture: true }));
    if (to !== from) move(from, to);
  }

  async function press(event) {
    if (event.key === 'Escape' && drag?.started) {
      event.stopPropagation();
      return stop();
    }
    const item = event.target.closest?.('[data-sort]');
    if (!event.altKey || !item || !list.contains(item) || !['ArrowUp', 'ArrowDown'].includes(event.key)) return;
    event.preventDefault();
    event.stopPropagation();
    const from = items().indexOf(item);
    const to = from + (event.key === 'ArrowUp' ? -1 : 1);
    if (to < 0 || to >= items().length) return;
    await move(from, to);
    await tick();
    items()[to]?.querySelector('button')?.focus();
  }

  const listeners = { pointerdown: down, pointermove: pointerMove, pointerup: up, pointercancel: stop };
  for (const [name, listener] of Object.entries(listeners)) list.addEventListener(name, listener);
  window.addEventListener('keydown', press, true);
  return () => {
    for (const [name, listener] of Object.entries(listeners)) list.removeEventListener(name, listener);
    window.removeEventListener('keydown', press, true);
  };
};
