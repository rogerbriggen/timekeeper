// Lets only one tab synchronize at a time. The browser releases the lock itself when the tab is closed.
const lockName = 'timekeeper-sync';

// Resolves as soon as the lock is held. It stays held until release() is called.
const request = options => new Promise((resolve, reject) =>
    navigator.locks.request(lockName, options, () => new Promise(release => resolve({ release }))).catch(reject));

export async function acquire(maxWait) {
    const none = { release() { } };

    // Missing if the app was opened with HTTP. The store rejects late responses, so that a sync without the lock does no harm.
    if (!navigator.locks) {
        return none;
    }

    const waiting = new AbortController();
    const timer = setTimeout(() => waiting.abort(), maxWait);
    try {
        return await request({ signal: waiting.signal });
    } catch (error) {
        // The other tab is probably frozen in the background. It must not stop the sync of this one.
        return waiting.signal.aborted ? await request({ steal: true }) : none;
    } finally {
        clearTimeout(timer);
    }
}
