// Registers the service worker and reports a waiting new version. Installed iOS apps are rarely closed
// completely, so without this a new version would not become active for a long time.
window.timekeeperUpdate = (() => {
    let waiting = null;
    let listener = null;
    let requested = false;

    const found = worker => {
        waiting = worker;
        listener?.();
    };

    if ('serviceWorker' in navigator) {
        navigator.serviceWorker.register('service-worker.js', { updateViaCache: 'none' }).then(registration => {
            const track = worker => worker?.addEventListener('statechange', () => {
                if (worker.state === 'installed' && navigator.serviceWorker.controller) {
                    found(worker);
                }
            });

            if (registration.waiting && navigator.serviceWorker.controller) {
                found(registration.waiting);
            }

            track(registration.installing);
            registration.addEventListener('updatefound', () => track(registration.installing));
            document.addEventListener('visibilitychange', () => {
                if (document.visibilityState === 'visible') {
                    registration.update().catch(() => { });
                }
            });
        }).catch(error => console.warn('Service worker registration failed', error));

        navigator.serviceWorker.addEventListener('controllerchange', () => {
            if (requested) {
                requested = false;
                location.reload();
            }
        });
    }

    return {
        onAvailable(callback) {
            listener = callback;
            if (waiting) {
                callback();
            }
        },
        apply() {
            // Another tab may have activated the new version already.
            if (!waiting || waiting.state !== 'installed') {
                location.reload();
                return;
            }

            requested = true;
            waiting.postMessage('skipWaiting');
        },
    };
})();
