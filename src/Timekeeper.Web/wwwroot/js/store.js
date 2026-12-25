// IndexedDB storage. Every exported function is exactly one transaction.
// Records: { id, date, activeDate?, dirty?, modified, json }. The indexes are sparse:
// activeDate exists only for entries which are neither deleted nor inactive, dirty only for unsynced ones.
const databaseName = 'timekeeper';
let connection = null;
let persistRequested = false;

function open() {
    connection ??= new Promise((resolve, reject) => {
        const request = indexedDB.open(databaseName, 1);
        request.onupgradeneeded = () => {
            const entries = request.result.createObjectStore('entries', { keyPath: 'id' });
            entries.createIndex('date', 'date');
            entries.createIndex('activeDate', 'activeDate');
            entries.createIndex('dirty', 'dirty');
            request.result.createObjectStore('meta');
        };
        request.onsuccess = () => {
            const database = request.result;

            // Do not block a newer version of the app in another tab.
            database.onversionchange = () => {
                database.close();
                connection = null;
            };
            database.onclose = () => connection = null;
            resolve(database);
        };
        request.onerror = () => {
            connection = null;
            reject(request.error);
        };
        request.onblocked = () => console.warn('The database is blocked by another tab.');
    });
    return connection;
}

// iOS Safari closes connections of apps in the background without telling.
const isConnectionLost = error => error?.name === 'InvalidStateError'
    || /connection.*(lost|closing)/i.test(error?.message ?? '');

async function transaction(stores, mode, work) {
    for (let attempt = 0; ; attempt++) {
        try {
            const database = await open();
            return await new Promise((resolve, reject) => {
                const tx = database.transaction(stores, mode);
                let result = null;
                tx.oncomplete = () => resolve(result);
                tx.onabort = () => reject(tx.error ?? new Error('The transaction was aborted.'));
                try {
                    work(tx, value => result = value);
                } catch (error) {
                    tx.abort();
                    reject(error);
                }
            });
        } catch (error) {
            if (attempt > 0 || !isConnectionLost(error)) {
                throw error;
            }

            // Nothing was committed, so the work can be repeated.
            connection = null;
        }
    }
}

const toArray = records => `[${records.map(r => r.json).join(',')}]`;

// Runs the steps one after the other, so that each one sees what the previous one has written.
function sequence(items, step, done) {
    let index = 0;
    const next = () => index < items.length ? step(items[index++], next) : done();
    next();
}

function read(request, then) {
    request.onsuccess = () => then(request.result);
}

export const getRange = (from, to) => transaction('entries', 'readonly', (tx, result) =>
    read(tx.objectStore('entries').index('date').getAll(IDBKeyRange.bound(from, to)), records => result(toArray(records))));

export const get = id => transaction('entries', 'readonly', (tx, result) =>
    read(tx.objectStore('entries').get(id), record => result(record?.json ?? null)));

export const getFirstDate = () => transaction('entries', 'readonly', (tx, result) =>
    read(tx.objectStore('entries').index('activeDate').openKeyCursor(), cursor => result(cursor?.key ?? null)));

export async function put(recordJson) {
    const record = JSON.parse(recordJson);
    await transaction('entries', 'readwrite', tx => tx.objectStore('entries').put({ ...record, dirty: 1 }));

    if (!persistRequested) {
        persistRequested = true;
        navigator.storage?.persist?.().catch(() => { });
    }
}

export function replace(recordJson, expectedModified) {
    const record = JSON.parse(recordJson);
    return transaction('entries', 'readwrite', (tx, result) => {
        const entries = tx.objectStore('entries');
        read(entries.get(record.id), stored => {
            const unchanged = stored?.modified === expectedModified;
            if (unchanged) {
                entries.put({ ...record, dirty: 1 });
            }

            result(unchanged);
        });
    });
}

export const getDirty = max => transaction('entries', 'readonly', (tx, result) =>
    read(tx.objectStore('entries').index('dirty').getAll(null, max), records => result(toArray(records))));

// Does the work only if the sync state is still the one with which the request was built, and reports whether it was.
// Compared by its values, because another version of the app may have written other JSON for the same state.
function ifSyncStateIs(expectedJson, tx, result, work) {
    const expected = JSON.parse(expectedJson ?? 'null');
    read(tx.objectStore('meta').get('sync'), storedJson => {
        const stored = JSON.parse(storedJson ?? 'null');
        const unchanged = stored?.datasetId === expected?.datasetId && stored?.cursor === expected?.cursor;
        result(unchanged);
        if (unchanged) {
            work();
        }
    });
}

export function applySync(pushedJson, receivedJson, expectedJson, state) {
    const pushed = JSON.parse(pushedJson);
    const received = JSON.parse(receivedJson);
    return transaction(['entries', 'meta'], 'readwrite', (tx, result) => {
        const entries = tx.objectStore('entries');
        const clearPushed = (key, next) => read(entries.get(key.id), record => {
            if (record && record.modified === key.modified) {
                delete record.dirty;
                entries.put(record);
            }

            next();
        });
        const storeReceived = (incoming, next) => read(entries.get(incoming.id), record => {
            // "modified" has a fixed width, so the comparison of the strings is exact.
            if (!record?.dirty || record.modified <= incoming.modified) {
                entries.put(incoming);
            }

            next();
        });

        ifSyncStateIs(expectedJson, tx, result, () => sequence(pushed, clearPushed, () =>
            sequence(received, storeReceived, () => tx.objectStore('meta').put(state, 'sync'))));
    });
}

export const getMeta = key => transaction('meta', 'readonly', (tx, result) =>
    read(tx.objectStore('meta').get(key), value => result(value ?? null)));

// Stores the value only if the present one is still the expected one, or if there is still none in the case of null.
export const replaceMeta = (key, value, expected) => transaction('meta', 'readwrite', (tx, result) => {
    const meta = tx.objectStore('meta');
    read(meta.get(key), stored => {
        const unchanged = (stored ?? null) === expected;
        if (unchanged) {
            meta.put(value, key);
        }

        result(unchanged);
    });
});

export const resetSync = (expectedJson, state) => transaction(['entries', 'meta'], 'readwrite', (tx, result) =>
    ifSyncStateIs(expectedJson, tx, result, () => read(tx.objectStore('entries').openCursor(), cursor => {
        if (cursor) {
            cursor.update({ ...cursor.value, dirty: 1 });
            cursor.continue();
        } else {
            tx.objectStore('meta').put(state, 'sync');
        }
    })));

// Counts a timestamp which a link adds now, unless there are already "max" within the window. All times are milliseconds.
export const countLink = (window, max) => transaction('meta', 'readwrite', (tx, result) => {
    const meta = tx.objectStore('meta');
    read(meta.get('links'), stored => {
        // Read only here, because the transaction may have waited for other tabs or for a suspended page.
        const now = Date.now();

        // A time after now is from before the clock was set back. Stored as now, it still ends after one window.
        const recent = (stored ?? []).map(time => Math.min(time, now)).filter(time => time > now - window);
        const isAllowed = recent.length < max;
        meta.put(isAllowed ? [...recent, now] : recent, 'links');
        result(isAllowed);
    });
});
