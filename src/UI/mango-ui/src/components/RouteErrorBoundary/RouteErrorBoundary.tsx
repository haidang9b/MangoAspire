import { Component, type ErrorInfo, type ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';

interface BoundaryProps {
    /** A change (the route's path) clears a caught error, so navigating away recovers. */
    resetKey: string;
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
        console.error('Route failed to render', error, info.componentStack);
    }

    componentDidUpdate(prevProps: BoundaryProps) {
        if (this.state.failed && prevProps.resetKey !== this.props.resetKey) {
            this.setState({ failed: false });
        }
    }

    render() {
        return this.state.failed ? <RouteLoadError /> : this.props.children;
    }
}

function RouteLoadError() {
    const { t } = useTranslation();

    return (
        <div className="route-loading" role="alert">
            <p>{t('common.loadFailed')}</p>
            <button type="button" className="route-error__reload" onClick={() => window.location.reload()}>
                {t('common.reload')}
            </button>
        </div>
    );
}

/**
 * Catches render errors from the routes, above all a lazy page whose chunk fails to download
 * (a flaky network, or a tab left open across a redeploy that changed the chunk hashes). Without
 * it React unmounts the whole app to a blank page.
 */
export function RouteErrorBoundary({ children }: { children: ReactNode }) {
    const { pathname } = useLocation();
    return <Boundary resetKey={pathname}>{children}</Boundary>;
}
