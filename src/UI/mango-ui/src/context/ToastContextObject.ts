import { createContext } from 'react';

export type ToastVariant = 'success' | 'error';

export interface ToastAction {
    label: string;
    to: string;
}

export interface ToastOptions {
    message: string;
    /** Defaults to 'success'. */
    variant?: ToastVariant;
    action?: ToastAction;
}

export interface Toast {
    id: number;
    message: string;
    variant: ToastVariant;
    action?: ToastAction;
}

export interface ToastContextType {
    showToast: (options: ToastOptions) => void;
    dismissToast: (id: number) => void;
}

/** How long a toast stays when nothing hovers or focuses it. */
export const TOAST_DURATION_MS: Record<ToastVariant, number> = { success: 3000, error: 5000 };

/** A new toast beyond this pushes out the oldest. */
export const MAX_TOASTS = 3;

export const ToastContext = createContext<ToastContextType | undefined>(undefined);
