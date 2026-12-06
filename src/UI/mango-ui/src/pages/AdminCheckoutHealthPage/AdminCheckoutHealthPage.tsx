import { useId, type CSSProperties } from 'react';
import { useTranslation } from 'react-i18next';
import { useApi, useFetch } from '@/hooks';
import { fetchFailure } from '@/hooks/useFetch';
import { PageMetadata } from '@/components';
import { CACHE_KEYS } from '@/constants';
import type { CheckoutHealthDto } from '@/types';
import './AdminCheckoutHealthPage.css';

/** The saga's steps, in the order it runs them. */
const STEPS = ['checkedOut', 'orderCreated', 'stockReserved', 'paymentSucceeded'] as const;
const FAILURES = ['failedAtStockReservation', 'failedAtPayment', 'failedByTimeout', 'failedAtUnknownStep'] as const;

interface BarRow {
    key: string;
    label: string;
    count: number;
    /** Share of the chart's whole (0–1); sets the bar length. */
    share: number;
    /** Shown on hover and keyboard focus. */
    detail: string;
}

const ratio = (part: number, whole: number) => (whole > 0 ? part / whole : 0);

export function AdminCheckoutHealthPage() {
    const { checkoutHealth: checkoutHealthService } = useApi();
    const { t, i18n } = useTranslation();

    const { data: health, isLoading, error, reload } = useFetch<CheckoutHealthDto>(
        CACHE_KEYS.CHECKOUT_HEALTH,
        async () => {
            const result = await checkoutHealthService.fetchCheckoutHealth();
            if (result.isError || !result.data) throw fetchFailure(result.errorMessage, 'checkoutHealth.loadError');
            return result.data;
        }
    );

    const formatCount = (value: number) => value.toLocaleString(i18n.language);
    const percentFormat = new Intl.NumberFormat(i18n.language, { style: 'percent', maximumFractionDigits: 1 });
    const formatPercent = (value: number) => percentFormat.format(value);

    return (
        <div className="checkout-health">
            <PageMetadata
                title={t('meta.adminTitle', { page: t('checkoutHealth.title') })}
                description={t('meta.checkoutHealthDescription')}
            />

            <header className="checkout-health__header">
                <div>
                    <h1 className="checkout-health__title">{t('checkoutHealth.title')}</h1>
                    <p className="checkout-health__subtitle">{t('checkoutHealth.subtitle')}</p>
                </div>
                <button className="checkout-health__refresh" onClick={reload} disabled={isLoading}>
                    {t('checkoutHealth.refresh')}
                </button>
            </header>

            {isLoading && !health && <p className="checkout-health__message">{t('common.loading')}</p>}

            {error && (
                <div className="checkout-health__message checkout-health__message--error" role="alert">
                    <span aria-hidden="true">⚠️</span> {error}
                </div>
            )}

            {health && health.checkedOut === 0 && (
                <p className="checkout-health__message">{t('checkoutHealth.empty')}</p>
            )}

            {health && health.checkedOut > 0 && (
                <HealthReport health={health} formatCount={formatCount} formatPercent={formatPercent} />
            )}
        </div>
    );
}

interface HealthReportProps {
    health: CheckoutHealthDto;
    formatCount: (value: number) => string;
    formatPercent: (value: number) => string;
}

function HealthReport({ health, formatCount, formatPercent }: HealthReportProps) {
    const { t } = useTranslation();
    const failed = FAILURES.reduce((sum, failure) => sum + health[failure], 0);

    const stepRows: BarRow[] = STEPS.map((step, index) => {
        const count = health[step];
        const ofCheckouts = formatPercent(ratio(count, health.checkedOut));
        return {
            key: step,
            label: t(`checkoutHealth.steps.${step}`),
            count,
            share: ratio(count, health.checkedOut),
            detail: index === 0
                ? t('checkoutHealth.steps.detailFirst', { percent: ofCheckouts })
                : t('checkoutHealth.steps.detail', {
                    percent: ofCheckouts,
                    previous: formatPercent(ratio(count, health[STEPS[index - 1]])),
                }),
        };
    });

    // "Unknown step" only exists for checkouts that failed before the saga recorded where.
    const failureRows: BarRow[] = FAILURES
        .filter(failure => failure !== 'failedAtUnknownStep' || health.failedAtUnknownStep > 0)
        .map(failure => {
            const share = ratio(health[failure], failed);
            const detail = t('checkoutHealth.failures.detail', { percent: formatPercent(share) });
            return {
                key: failure,
                label: t(`checkoutHealth.failures.${failure}`),
                count: health[failure],
                share,
                detail: failure === 'failedAtUnknownStep'
                    ? `${detail} · ${t('checkoutHealth.failures.unknownHint')}`
                    : detail,
            };
        });

    return (
        <>
            <section className="checkout-health__tiles" aria-label={t('checkoutHealth.title')}>
                <StatTile label={t('checkoutHealth.tiles.checkedOut')} value={formatCount(health.checkedOut)} />
                <StatTile
                    label={t('checkoutHealth.tiles.completed')}
                    value={formatCount(health.paymentSucceeded)}
                    note={t('checkoutHealth.tiles.shareOfCheckouts', { percent: formatPercent(ratio(health.paymentSucceeded, health.checkedOut)) })}
                />
                <StatTile label={t('checkoutHealth.tiles.inProgress')} value={formatCount(health.inProgress)} />
                <StatTile
                    label={t('checkoutHealth.tiles.failed')}
                    value={formatCount(failed)}
                    note={t('checkoutHealth.tiles.shareOfCheckouts', { percent: formatPercent(ratio(failed, health.checkedOut)) })}
                />
            </section>

            <BarChart
                title={t('checkoutHealth.steps.title')}
                description={t('checkoutHealth.steps.description')}
                rows={stepRows}
                tone="step"
                formatCount={formatCount}
            />

            {failed > 0 ? (
                <BarChart
                    title={t('checkoutHealth.failures.title')}
                    description={t('checkoutHealth.failures.description')}
                    rows={failureRows}
                    tone="failure"
                    formatCount={formatCount}
                />
            ) : (
                <p className="checkout-health__message">{t('checkoutHealth.failures.none')}</p>
            )}
        </>
    );
}

interface StatTileProps {
    label: string;
    value: string;
    note?: string;
}

function StatTile({ label, value, note }: StatTileProps) {
    return (
        <div className="health-tile">
            <span className="health-tile__label">{label}</span>
            <span className="health-tile__value">{value}</span>
            {note && <span className="health-tile__note">{note}</span>}
        </div>
    );
}

interface BarChartProps {
    title: string;
    description: string;
    rows: BarRow[];
    tone: 'step' | 'failure';
    formatCount: (value: number) => string;
}

/** Horizontal bars on one shared scale; the count sits at each bar's tip, the detail in a tooltip. */
function BarChart({ title, description, rows, tone, formatCount }: BarChartProps) {
    const chartId = useId();

    return (
        <figure className={`health-chart health-chart--${tone}`}>
            <figcaption>
                <h2 className="health-chart__title">{title}</h2>
                <p className="health-chart__description">{description}</p>
            </figcaption>
            <ul className="health-bars">
                {rows.map(row => {
                    const tooltipId = `${chartId}-${row.key}`;
                    return (
                        <li
                            key={row.key}
                            className="health-bars__row"
                            tabIndex={0}
                            aria-describedby={tooltipId}
                            style={{ '--share': row.share } as CSSProperties}
                        >
                            <span className="health-bars__label">{row.label}</span>
                            <span className="health-bars__track">
                                <span className="health-bars__fill" />
                                <span className="health-bars__value">{formatCount(row.count)}</span>
                                <span className="health-bars__tooltip" role="tooltip" id={tooltipId}>
                                    <strong>{formatCount(row.count)}</strong> {row.label}
                                    <br />
                                    {row.detail}
                                </span>
                            </span>
                        </li>
                    );
                })}
            </ul>
        </figure>
    );
}
