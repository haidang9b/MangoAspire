export interface ResultModel<T> {
    data: T;
    isError: boolean;
    errorMessage?: string;
}

/**
 * A message kept in component state: the server's own text when it sent one, else a translation
 * key. Translated when rendered (`text || t(key)`), so it follows the language selector.
 */
export interface UiMessage {
    text?: string;
    key: string;
}

export interface PagedModel<T> {
    pageIndex: number;
    pageSize: number;
    count: number;
    data: T[];
}

// Alias for compatibility during refactoring
export type PaginatedItems<T> = PagedModel<T>;
