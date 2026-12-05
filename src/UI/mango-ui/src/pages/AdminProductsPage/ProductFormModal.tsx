import { useState } from 'react';
import { isAxiosError } from 'axios';
import { useApi } from '@/hooks/useApi';
import { TextBox, SelectBox, Modal } from '@/components';
import { useTranslation } from 'react-i18next';
import { EMPTY_FORM, productToForm, type FormState } from './ProductFormHelpers';
import type { Product, CatalogType } from '@/types/product';
import type { ResultModel } from '@/types';
import type { CreateProductRequest, UpdateProductRequest } from '@/api/productsApi';

export interface ProductFormModalProps {
    editing: Product | null;
    catalogTypes: CatalogType[];
    onClose: () => void;
    onSaved: () => void;
}

export function ProductFormModal({ editing, catalogTypes, onClose, onSaved }: ProductFormModalProps) {
    const { products: productsService } = useApi();
    const { t } = useTranslation();
    const [form, setForm] = useState<FormState>(editing ? productToForm(editing) : EMPTY_FORM);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const set = (field: keyof FormState) => (
        e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>
    ) => setForm(prev => ({ ...prev, [field]: e.target.value }));

    const handleCatalogTypeChange = (e: React.ChangeEvent<HTMLSelectElement>) => {
        const val = e.target.value;
        const type = catalogTypes.find(ct => String(ct.id) === val);
        setForm(prev => ({
            ...prev,
            catalogTypeId: val,
            categoryName: type?.type ?? prev.categoryName,
        }));
    };

    const handleSubmit = async (e: React.FormEvent) => {
        e.preventDefault();
        setSaving(true);
        setError(null);

        const base: CreateProductRequest = {
            name: form.name.trim(),
            price: parseFloat(form.price),
            description: form.description.trim(),
            categoryName: form.categoryName.trim(),
            catalogTypeId: form.catalogTypeId ? parseInt(form.catalogTypeId) : undefined,
            imageUrl: form.imageUrl.trim(),
            stock: parseInt(form.stock),
        };

        try {
            let result;
            if (editing) {
                const payload: UpdateProductRequest = { ...base, id: editing.id, version: editing.version };
                result = await productsService.updateProduct(payload);
            } else {
                result = await productsService.createProduct(base);
            }

            if (result.isError) {
                setError(result.errorMessage ?? 'An error occurred.');
            } else {
                onSaved();
            }
        } catch (err) {
            // Products.API refuses invalid input (e.g. markup in the description) with a 400 whose
            // ResultModel body carries the reason; anything else keeps the generic message.
            const apiMessage = isAxiosError<ResultModel<string>>(err) ? err.response?.data?.errorMessage : undefined;
            setError(typeof apiMessage === 'string' && apiMessage.trim() !== ''
                ? apiMessage
                : (t('common.error') || 'Could not connect to the server.'));
        } finally {
            setSaving(false);
        }
    };

    return (
        <Modal
            title={editing ? (t('admin.editProduct') || 'Edit Product') : (t('admin.createProduct') || 'New Product')}
            isOpen={true}
            onClose={onClose}
            footer={
                <>
                    <button type="button" className="btn-secondary" onClick={onClose}>{t('common.cancel')}</button>
                    <button type="submit" form="product-form" className="btn-primary" disabled={saving}>
                        {saving ? t('common.loading') : editing ? t('common.save') : t('admin.createProduct')}
                    </button>
                </>
            }
        >
            <form id="product-form" className="modal__form" onSubmit={handleSubmit}>
                <div className="form-row">
                    <TextBox
                        id="pm-name"
                        label={`${t('products.title')} *`}
                        value={form.name}
                        onChange={set('name')}
                        required
                    />
                    <TextBox
                        id="pm-price"
                        label={`${t('products.price')} *`}
                        type="number"
                        step="0.01"
                        min="0.01"
                        value={form.price}
                        onChange={set('price')}
                        required
                    />
                </div>

                <div className="form-row">
                    <SelectBox
                        id="pm-type"
                        label={t('products.category')}
                        value={form.catalogTypeId}
                        onChange={handleCatalogTypeChange}
                    >
                        <option value="">— {t('common.select')} —</option>
                        {catalogTypes.map(ct => (
                            <option key={ct.id} value={ct.id}>{ct.type}</option>
                        ))}
                    </SelectBox>

                    <TextBox
                        id="pm-stock"
                        label={`${t('admin.stock') || 'Stock'} *`}
                        type="number"
                        min="0"
                        value={form.stock}
                        onChange={set('stock')}
                        required
                    />
                </div>

                <TextBox
                    id="pm-imageUrl"
                    label={`${t('admin.imageUrl') || 'Image URL'} *`}
                    value={form.imageUrl}
                    onChange={set('imageUrl')}
                    required
                />

                <div className="form-group">
                    <label htmlFor="pm-description">{t('products.description') || 'Description'} *</label>
                    <textarea
                        id="pm-description"
                        className="form-control"
                        rows={4}
                        value={form.description}
                        onChange={set('description')}
                        required
                    />
                </div>

                {error && <p className="form-error">⚠️ {error}</p>}
            </form>
        </Modal>
    );
}
