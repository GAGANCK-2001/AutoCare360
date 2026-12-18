export interface CustomerRequest {
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string;
}

export interface Customer extends CustomerRequest {
  id: string;
}

export interface CustomerPage {
  items: Customer[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
}

export interface CustomerQuery {
  pageNumber: number;
  pageSize: number;
  search: string;
  firstName: string;
  lastName: string;
  email: string;
  sortBy: 'createdAtUtc' | 'firstName' | 'lastName' | 'email';
  sortDirection: 'asc' | 'desc';
}

export interface ProblemDetails {
  status?: number;
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}
