import { useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Modal, TextBox } from '@/components';
import { useApi } from '@/hooks/useApi';
import type { Coupon } from '@/types';
import { getErrorMessage } from './couponErrors';

interface CouponFormData {
    code: string;
    discountAmount: number;
}

export interface CouponFormModalProps {
    /** The coupon being edited, or null to create one. */
    editing: Coupon | null;
    /** Codes already in use, so a duplicate is refused in the page's language before sending. */
    existingCodes: readonly string[];
    onClose: () => void;
    onSaved: () => void;
}

/**
 * Mirrors CreateCoupon's and UpdateCoupon's validators, so every mistake an admin can make is
 * caught here, translated, before the round trip. The API's own messages are English only; they
 * remain the fallback for a race, such as another admin creating the same code meanwhile.
 */
const CODE_PATTERN = /^[A-Za-z0-9_-]+$/;

/** Whole cents only. Compared with a tolerance because 2.55 * 100 is 254.99999999999997 in floating point. */
const hasAtMostTwoDecimals = (value: number) => Math.abs(value * 100 - Math.round(value * 100)) < 1e-9;

export function CouponFormModal({ editing, existingCodes, onClose, onSaved }: CouponFormModalProps) {
    const { coupons: couponsService } = useApi();
    const { t } = useTranslation();
    const [error, setError] = useState<string | null>(null);
    // Upper-cased like the codes the API stores, so "summer10" matches "SUMMER10".
    const takenCodes = useMemo(() => new Set(existingCodes.map(code => code.toUpperCase())), [existingCodes]);
    const {
        register,
        handleSubmit,
        formState: { errors, isSubmitting },
    } = useForm<CouponFormData>({
        defaultValues: { code: editing?.code ?? '', discountAmount: editing?.discountAmount },
    });

    const onSubmit = async (form: CouponFormData) => {
        setError(null);
        try {
            const result = editing
                ? await couponsService.updateCoupon(editing.id, { discountAmount: form.discountAmount })
                : await couponsService.createCoupon({ code: form.code, discountAmount: form.discountAmount });

            if (result.isError) {
                setError(result.errorMessage ?? t('admin.coupons.saveFailed'));
            } else {
                onSaved();
            }
        } catch (err) {
            setError(getErrorMessage(err, t('admin.coupons.saveFailed')));
        }
    };

    return (
        <Modal
            title={editing ? t('admin.coupons.edit') : t('admin.coupons.create')}
            isOpen={true}
            onClose={onClose}
            size="sm"
            footer={
                <>
                    <button type="button" className="btn-secondary" onClick={onClose}>{t('common.cancel')}</button>
                    <button type="submit" form="coupon-form" className="btn-primary" disabled={isSubmitting}>
                        {isSubmitting ? t('common.loading') : editing ? t('common.save') : t('admin.coupons.create')}
                    </button>
                </>
            }
        >
            <form id="coupon-form" className="modal__form" onSubmit={handleSubmit(onSubmit)} noValidate>
                {editing ? (
                    <TextBox
                        id="cm-code"
                        label={t('admin.coupons.code')}
                        className="coupon-code-input"
                        value={editing.code}
                        disabled
                    />
                ) : (
                    <TextBox
                        id="cm-code"
                        label={`${t('admin.coupons.code')} *`}
                        className="coupon-code-input"
                        maxLength={50}
                        autoComplete="off"
                        autoFocus
                        error={errors.code?.message}
                        {...register('code', {
                            // Stored upper-case by the API; trimmed and upper-cased here so the
                            // pattern check sees what will be saved.
                            setValueAs: (value: string) => value.trim().toUpperCase(),
                            required: t('admin.coupons.codeRequired'),
                            maxLength: { value: 50, message: t('admin.coupons.codeTooLong') },
                            pattern: { value: CODE_PATTERN, message: t('admin.coupons.codeInvalid') },
                            validate: (value: string) => !takenCodes.has(value) || t('admin.coupons.codeExists'),
                        })}
                    />
                )}
                <p className="coupon-form__hint">{t('admin.coupons.codeHint')}</p>

                <TextBox
                    id="cm-discount"
                    label={`${t('admin.coupons.discountAmount')} *`}
                    type="number"
                    step="0.01"
                    min="0.01"
                    error={errors.discountAmount?.message}
                    {...register('discountAmount', {
                        valueAsNumber: true,
                        validate: (value: number) =>
                            (Number.isFinite(value) && value > 0 && hasAtMostTwoDecimals(value)) || t('admin.coupons.discountInvalid'),
                    })}
                />

                {error && <p className="form-error">⚠️ {error}</p>}
            </form>
        </Modal>
    );
}
