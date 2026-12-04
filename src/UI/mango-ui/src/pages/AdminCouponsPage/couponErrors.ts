import { isAxiosError } from 'axios';
import type { ResultModel } from '@/types';

/**
 * Coupons.API refuses a request (validation, duplicate code) with HTTP 400 and a ResultModel body,
 * so axios throws and the reason sits in the response. A 401/403 has no body and gets the fallback.
 */
export function getErrorMessage(err: unknown, fallback: string): string {
    if (isAxiosError<ResultModel<string>>(err)) {
        return err.response?.data?.errorMessage || fallback;
    }
    return fallback;
}
