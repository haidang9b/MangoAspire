import { Component, type ErrorInfo, type ReactNode } from 'react';
import './ErrorBoundary.css';

interface ErrorBoundaryProps {
    /** Names the boundary in the console log. */
    scope: string;
    message: string;
    reloadLabel: string;
    /** A new value clears the error, so a route boundary recovers when the user navigates away. */
    resetKey?: string;
    /** Fill the viewport: used when nothing of the app is left around the message. */
    fullPage?: boolean;
    children: ReactNode;
}

interface ErrorBoundaryState {
    failed: boolean;
}

/**
 * Shows a message and a reload button instead of letting a render error unmount everything above
 * it. The button reloads the page: React.lazy keeps a failed import, so rendering again would fail
 * again. Wrapped by `RouteErrorBoundary` (per route) and `AppErrorBoundary` (the whole app).
 */
export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
    state: ErrorBoundaryState = { failed: false };

    static getDerivedStateFromError(): ErrorBoundaryState {
        return { failed: true };
    }

    componentDidCatch(error: Error, info: ErrorInfo) {
        console.error(`${this.props.scope} failed to render:`, error, info.componentStack);
    }

    componentDidUpdate(previous: ErrorBoundaryProps) {
        if (this.state.failed && previous.resetKey !== this.props.resetKey) {
            this.setState({ failed: false });
        }
    }

    render() {
        if (!this.state.failed) return this.props.children;

        return (
            <div className={`error-fallback${this.props.fullPage ? ' error-fallback--page' : ''}`} role="alert">
                <p className="error-fallback__message">{this.props.message}</p>
                <button className="error-fallback__reload" onClick={() => window.location.reload()}>
                    {this.props.reloadLabel}
                </button>
            </div>
        );
    }
}
