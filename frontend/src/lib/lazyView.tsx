import React, { lazy, Suspense } from 'react';

/** A view in its own chunk, fetched the first time it is rendered. Has its own boundary so the launcher around it stays up. */
export function lazyView<P extends object>(load: () => Promise<React.ComponentType<P>>): React.FC<P> {
  const View = lazy(() => load().then((component) => ({ default: component as React.ComponentType<any> })));
  return (props) => (
    <Suspense fallback={null}>
      <View {...props} />
    </Suspense>
  );
}
