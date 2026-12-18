import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { CustomerQuery } from './customer.models';
import { CustomerService } from './customer.service';

const endpoint = '/api/v1/customers';
const customer = { id: 'id-1', firstName: 'Ada', lastName: 'Test', email: 'ada@example.test', phoneNumber: '555-0100' };
const { id, ...body } = customer;
const query: CustomerQuery = {
  search: '', firstName: '', lastName: '', email: '',
  sortBy: 'createdAtUtc', sortDirection: 'desc', pageNumber: 1, pageSize: 10,
};

describe('CustomerService', () => {
  let service: CustomerService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(CustomerService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends all list parameters on the relative GET URL', () => {
    const filters: CustomerQuery = {
      search: ' Ada & Test ', firstName: 'Ada', lastName: 'Test', email: '+ada@example.test',
      sortBy: 'lastName', sortDirection: 'asc', pageNumber: 2, pageSize: 5,
    };
    const page = {
      items: [customer], pageNumber: 2, pageSize: 5, totalCount: 6, totalPages: 2,
      hasPreviousPage: true, hasNextPage: false,
    };
    let result;
    service.list(filters).subscribe(value => result = value);
    const request = http.expectOne(req => req.url === endpoint && req.method === 'GET');
    expect(Object.fromEntries(request.request.params.keys().map(key => [key, request.request.params.get(key)])))
      .toEqual({ ...filters, search: 'Ada & Test', pageNumber: '2', pageSize: '5' });
    request.flush(page);
    expect(result).toEqual(page);
  });

  it('omits blank and whitespace-only parameters', () => {
    service.list({ ...query, search: '   ', firstName: '\t', email: ' ' }).subscribe();
    const request = http.expectOne(req => req.url === endpoint && req.method === 'GET');
    expect(request.request.params.keys().sort()).toEqual(['pageNumber', 'pageSize', 'sortBy', 'sortDirection']);
    request.flush({});
  });

  it('encodes a customer ID as one URL segment', () => {
    service.get('a/b?#').subscribe(value => expect(value).toEqual(customer));
    http.expectOne({ method: 'GET', url: endpoint + '/a%2Fb%3F%23' }).flush(customer);
  });

  it('posts the registration payload to the collection', () => {
    service.create(body).subscribe(value => expect(value).toEqual(customer));
    const request = http.expectOne({ method: 'POST', url: endpoint });
    expect(request.request.body).toEqual(body);
    request.flush(customer, { status: 201, statusText: 'Created' });
  });

  it('puts the update payload at the requested customer ID', () => {
    service.update(id, body).subscribe(value => expect(value).toEqual(customer));
    const request = http.expectOne({ method: 'PUT', url: endpoint + '/' + id });
    expect(request.request.body).toEqual(body);
    request.flush(customer);
  });

  it('deletes a specific customer and completes after 204', () => {
    let completed = false;
    service.delete(id).subscribe({ complete: () => completed = true });
    http.expectOne({ method: 'DELETE', url: endpoint + '/' + id })
      .flush(null, { status: 204, statusText: 'No Content' });
    expect(completed).toBe(true);
  });

  it('propagates HTTP status and Problem Details to the caller', () => {
    const problem = { status: 409, title: 'Conflict' };
    let error: HttpErrorResponse | undefined;
    service.create(body).subscribe({ error: value => error = value });
    http.expectOne({ method: 'POST', url: endpoint })
      .flush(problem, { status: 409, statusText: 'Conflict' });
    expect(error).toBeInstanceOf(HttpErrorResponse);
    expect(error).toMatchObject({ status: 409, error: problem });
  });
});
