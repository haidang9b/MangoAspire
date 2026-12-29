import { isAxiosError } from 'axios';
import type { ResultModel } from '@/types';

export interface ApiError {
    /** The reason in the server's ResultModel body, if it sent one. */
    message?: string;
    /** False when the request never reached a server. */
    hasResponse: boolean;
}

/** What a failed request says about itself, or null for an error that isn't one. */
export function readApiError(err: unknown): ApiError | null {
    if (!isAxiosError<ResultModel<unknown>>(err)) return null;
    const message = err.response?.data?.errorMessage;
    return {
        message: typeof message === 'string' ? message : undefined,
        hasResponse: err.response !== undefined,
    };
}
