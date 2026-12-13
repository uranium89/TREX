import '@testing-library/jest-dom/vitest';

import { configure } from '@testing-library/dom';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';

// Ant Design rendering in jsdom is slow under parallel workers; allow longer findBy waits.
configure({ asyncUtilTimeout: 15000 });

afterEach(() => {
  cleanup();
});

// jsdom lacks matchMedia/ResizeObserver which Ant Design Layout/Table rely on.
if (typeof window !== 'undefined' && window.matchMedia === undefined) {
  Object.defineProperty(window, 'matchMedia', {
    writable: true,
    value: (query: string) => ({
      matches: false,
      media: query,
      onchange: null,
      addListener: () => undefined,
      removeListener: () => undefined,
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
      dispatchEvent: () => false
    })
  });
}

if (typeof globalThis.ResizeObserver === 'undefined') {
  class ResizeObserverStub {
    observe(): void {
      // no-op: jsdom has no layout engine to observe.
    }

    unobserve(): void {
      // no-op
    }

    disconnect(): void {
      // no-op
    }
  }

  globalThis.ResizeObserver = ResizeObserverStub;
}
