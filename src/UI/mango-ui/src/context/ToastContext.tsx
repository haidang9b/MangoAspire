import { useCallback, useMemo, useRef, useState, type ReactNode } from 'react';
import { ToastViewport } from '@/components/Toast';
import { MAX_TOASTS, ToastContext, type Toast, type ToastOptions } from './ToastContextObject';

export function ToastProvider({ children }: { children: ReactNode }) {
    const [toasts, setToasts] = useState<Toast[]>([]);
    const nextId = useRef(0);

    const showToast = useCallback((options: ToastOptions) => {
        nextId.current += 1;
        const toast: Toast = { variant: 'success', ...options, id: nextId.current };
        setToasts(prev => [...prev, toast].slice(-MAX_TOASTS));
    }, []);

    const dismissToast = useCallback((id: number) => {
        setToasts(prev => prev.filter(toast => toast.id !== id));
    }, []);

    const value = useMemo(() => ({ showToast, dismissToast }), [showToast, dismissToast]);

    return (
        <ToastContext.Provider value={value}>
            {children}
            <ToastViewport toasts={toasts} onDismiss={dismissToast} />
        </ToastContext.Provider>
    );
}
