import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { isAxiosError } from 'axios';
import type { TFunction } from 'i18next';
import type { ResultModel } from '@/types';

interface CacheEntry<T> {
    data: T;
    timestamp: number;
}

// Module-level cache shared across all hook instances
const cache = new Map<string, CacheEntry<unknown>>();

interface UseFetchOptions {
    /** Cache time-to-live in milliseconds. Default: 60000 (1 min) */
    ttl?: number;
    /** Set to false to skip the fetch (e.g. when a required param is missing) */
    enabled?: boolean;
}

interface UseFetchResult<T> {
    data: T | null;
    isLoading: boolean;
    /** The failure, translated when rendered, so it follows the language selector. */
    error: string | null;
    reload: () => void;
}

/** Thrown by a fetcher for a message the SPA owns; useFetch translates `key` when it renders. */
export class LocalizedError extends Error {
    readonly key: string;

    constructor(key: string) {
        super(key);
        this.key = key;
    }
}

/** What a fetcher throws on a failed result: the server's own message if it sent one, else `key`. */
export function fetchFailure(serverMessage: string | null | undefined, key: string): Error {
    return serverMessage ? new Error(serverMessage) : new LocalizedError(key);
}

function describeFailure(failure: unknown, t: TFunction): string {
    if (failure instanceof LocalizedError) return t(failure.key);
    if (isAxiosError<ResultModel<unknown>>(failure)) {
        // axios' own message ("Request failed with status code 500") is English and says little.
        return failure.response?.data?.errorMessage
            || t(failure.response ? 'common.error' : 'common.connectionError');
    }
    // A plain Error carries the server's own message (fetchFailure).
    if (failure instanceof Error && failure.message) return failure.message;
    return t('common.unexpectedError');
}

/**
 * Generic fetch hook with stale-while-revalidate caching.
 *
 * On first mount: shows loading until data arrives, then caches it.
 * On subsequent mounts (within TTL): returns cached data immediately
 * (no loading flash), then silently re-fetches in the background.
 *
 * @param cacheKey  Unique string key for this request (include params)
 * @param fetcher   Async function that returns the data (or throws)
 * @param options   ttl, enabled
 */
export function useFetch<T>(
    cacheKey: string,
    fetcher: () => Promise<T>,
    options: UseFetchOptions = {}
): UseFetchResult<T> {
    const { ttl = 60_000, enabled = true } = options;
    const { t } = useTranslation();

    const getCached = (): T | null => {
        const entry = cache.get(cacheKey) as CacheEntry<T> | undefined;
        if (!entry) return null;
        if (Date.now() - entry.timestamp > ttl) {
            cache.delete(cacheKey);
            return null;
        }
        return entry.data;
    };

    const cached = getCached();

    const [data, setData] = useState<T | null>(cached);
    const [isLoading, setIsLoading] = useState(!cached && enabled);
    // The thrown value, not its text: translated at render time.
    const [failure, setFailure] = useState<{ cause: unknown } | null>(null);
    const [tick, setTick] = useState(0);

    // Track the latest cacheKey to handle key changes mid-flight
    const keyRef = useRef(cacheKey);
    keyRef.current = cacheKey;

    const reload = useCallback(() => {
        cache.delete(cacheKey);
        setTick((t) => t + 1);
    }, [cacheKey]);

    useEffect(() => {
        if (!enabled) return;

        let cancelled = false;
        const currentKey = cacheKey;

        const fresh = getCached();
        if (fresh) {
            setData(fresh);
            setIsLoading(false);
            // Still re-fetch in background to keep data fresh
        } else {
            setIsLoading(true);
        }

        const run = async () => {
            try {
                const result = await fetcher();
                if (cancelled || keyRef.current !== currentKey) return;
                cache.set(currentKey, { data: result, timestamp: Date.now() });
                setData(result);
                setFailure(null);
            } catch (err) {
                if (cancelled) return;
                setFailure({ cause: err });
            } finally {
                if (!cancelled) setIsLoading(false);
            }
        };

        run();
        return () => { cancelled = true; };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [cacheKey, enabled, tick]);

    return { data, isLoading, error: failure ? describeFailure(failure.cause, t) : null, reload };
}
