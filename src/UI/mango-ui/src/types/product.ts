export interface CatalogType {
    id: number;
    type: string;
}

export interface Product {
    id: string;
    name: string;
    price: number;
    description: string;
    imageUrl: string;
    catalogTypeId: number;
    categoryName?: string;
    catalogType?: CatalogType;
    stock: number;
    /** Row version the product was read at; sent back on update so a stale edit is refused. */
    version?: number;
}

/** One product's stock, as returned by GET /api/products/stock-levels. */
export interface StockLevel {
    id: string;
    name: string;
    stock: number;
    /** True when stock is strictly below the reorder threshold. */
    isLowStock: boolean;
}

export interface StockLevels {
    reorderThreshold: number;
    /** Every product, lowest stock first, then by name. */
    products: StockLevel[];
}
