import { useEffect, useState, type FocusEvent } from 'react';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { TOAST_DURATION_MS, type Toast } from '@/context/ToastContextObject';
import './Toast.css';

interface Props {
    toasts: Toast[];
    onDismiss: (id: number) => void;
}

/** Fixed in the bottom-right corner, above the chat button; the newest toast is at the bottom. */
export function ToastViewport({ toasts, onDismiss }: Props) {
    return (
        <div className="toast-viewport">
            {toasts.map(toast => (
                <ToastItem key={toast.id} toast={toast} onDismiss={onDismiss} />
            ))}
        </div>
    );
}

function ToastItem({ toast, onDismiss }: { toast: Toast; onDismiss: (id: number) => void }) {
    const { t } = useTranslation();
    const { id, message, variant, action } = toast;
    const [hovered, setHovered] = useState(false);
    const [focused, setFocused] = useState(false);

    // The timer stops while the toast is hovered or focused, and starts again from the full time.
    useEffect(() => {
        if (hovered || focused) return;
        const timer = window.setTimeout(() => onDismiss(id), TOAST_DURATION_MS[variant]);
        return () => window.clearTimeout(timer);
    }, [hovered, focused, id, variant, onDismiss]);

    const handleBlur = (e: FocusEvent<HTMLDivElement>) => {
        if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setFocused(false);
    };

    return (
        <div
            className={`toast toast--${variant}`}
            role={variant === 'error' ? 'alert' : 'status'}
            onMouseEnter={() => setHovered(true)}
            onMouseLeave={() => setHovered(false)}
            onFocus={() => setFocused(true)}
            onBlur={handleBlur}
        >
            <div className="toast__body">
                <p className="toast__message">{message}</p>
                {action && (
                    <Link className="toast__action" to={action.to} onClick={() => onDismiss(id)}>
                        {action.label}
                    </Link>
                )}
            </div>
            <button
                type="button"
                className="toast__close"
                aria-label={t('common.close')}
                onClick={() => onDismiss(id)}
            >
                ✕
            </button>
        </div>
    );
}
