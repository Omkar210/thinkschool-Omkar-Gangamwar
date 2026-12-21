// Mirrors QuotesApi/Contracts/QuoteResponse.cs and QuotePageResponse.cs (JSON is camelCase).
export interface Quote {
  id: number;
  author: string;
  text: string;
}

export interface QuotePage {
  page: number;
  size: number;
  totalCount: number;
  items: Quote[];
}
