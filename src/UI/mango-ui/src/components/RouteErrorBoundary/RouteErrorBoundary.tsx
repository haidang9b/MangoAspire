import { Component, type ErrorInfo, type ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import './RouteErrorBoundary.css';

interface BoundaryProps {
    /** A new value (the next route) clears the error, so the other links keep working. */
    resetKey: string;
    message: string;
    retryLabel: string;
    children: ReactNode;
}

interface BoundaryState {
    failed: boolean;
}

class Boundary extends Component<BoundaryProps, BoundaryState> {
    state: BoundaryState = { failed: false };

    static getDerivedStateFromError(): BoundaryState {
        return { failed: true };
    }

    componentDidCatch(error: Error, info: ErrorInfo) {
        console.error('Route failed to render:', error, info.componentStack);
    }

    componentDidUpdate(previous: BoundaryProps) {
        if (this.state.failed && previous.resetKey !== this.props.resetKey) {
            this.setState({ failed: false });
        }
    }

    render() {
        if (!this.state.failed) return this.props.children;

        // React.lazy keeps a failed import, so recovering means loading the page again.
        return (
            <div className="route-error" role="alert">
                <p className="route-error__message">{this.props.message}</p>
                <button className="route-error__retry" onClick={() => window.location.reload()}>
                    {this.props.retryLabel}
                </button>
            </div>
        );
    }
}

/**
 * Keeps a page that fails to load or render, such as a lazy route whose chunk didn't download,
 * from blanking the whole app: the navbar stays and the page offers a reload.
 */
export function RouteErrorBoundary({ children }: { children: ReactNode }) {
    const { pathname } = useLocation();
    const { t } = useTranslation();

    return (
        <Boundary resetKey={pathname} message={t('common.pageLoadError')} retryLabel={t('common.retry')}>
            {children}
        </Boundary>
    );
}
