import type React from 'react';

let lastPointerX = -1;
let lastPointerY = -1;
let lastHoverSelectAt = 0;

export function clearHoverSelection(): void {
  lastHoverSelectAt = 0;
}

if (typeof window !== 'undefined') {
  window.addEventListener('keydown', clearHoverSelection, { capture: true });
}

/**
 * Updates selection when the mouse cursor actually moves over a list item.
 * Ignores unchanged coordinates so keyboard scrolling or query filtering
 * underneath a stationary cursor never hijacks the active selection.
 */
export function selectOnHover(
  e: React.MouseEvent,
  targetIndex: number,
  currentIndex: number,
  setIndex: (idx: number) => void,
): void {
  if (e.clientX === lastPointerX && e.clientY === lastPointerY) return;
  lastPointerX = e.clientX;
  lastPointerY = e.clientY;
  if (targetIndex === currentIndex) return;
  lastHoverSelectAt = performance.now();
  setIndex(targetIndex);
}

/**
 * True right after a mouse-hover selection so scrollIntoView effects
 * don't jump the list under the user's cursor.
 */
export function isHoverSelection(): boolean {
  return lastHoverSelectAt > 0 && performance.now() - lastHoverSelectAt < 100;
}
