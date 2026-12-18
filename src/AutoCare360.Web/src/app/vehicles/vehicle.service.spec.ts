import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { VehicleDetails, VehicleQuery } from './vehicle.models';
import { VehicleService } from './vehicle.service';

const url = '/api/v1/vehicles';
const details: VehicleDetails = { registrationNumber: 'QA-101', make: 'Toyota', model: 'Corolla', year: 2024 };
const query: VehicleQuery = {
  search: '', customerId: '', make: '', model: '', year: null,
  sortBy: 'createdAtUtc', sortDirection: 'desc', pageNumber: 1, pageSize: 10,
};

describe('VehicleService', () => {
  let api: VehicleService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(VehicleService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists through a relative GET with every query parameter', () => {
    api.list({
      ...query, search: 'Toyota & Sons', customerId: 'owner', make: 'Toyota', model: 'Corolla',
      year: 2024, sortBy: 'year', sortDirection: 'asc', pageNumber: 2, pageSize: 5,
    }).subscribe();
    const request = http.expectOne(req => req.url === url && req.method === 'GET');
    expect(Object.fromEntries(request.request.params.keys().map(key => [key, request.request.params.get(key)]))).toEqual({
      search: 'Toyota & Sons', customerId: 'owner', make: 'Toyota', model: 'Corolla',
      year: '2024', sortBy: 'year', sortDirection: 'asc', pageNumber: '2', pageSize: '5',
    });
    request.flush({});
  });

  it('omits inactive filters', () => {
    api.list(query).subscribe();
    const request = http.expectOne(req => req.url === url && req.method === 'GET');
    expect(request.request.params.keys().sort()).toEqual(['pageNumber', 'pageSize', 'sortBy', 'sortDirection']);
    request.flush({});
  });

  it('encodes a vehicle ID as one GET path segment', () => {
    api.get('a/b?#').subscribe();
    http.expectOne({ method: 'GET', url: url + '/a%2Fb%3F%23' }).flush(details);
  });

  it('posts details and owner to the collection', () => {
    const payload = { ...details, customerId: 'owner' };
    api.create(payload).subscribe();
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toEqual(payload);
    request.flush(payload, { status: 201, statusText: 'Created' });
  });

  it('puts only editable details at the vehicle URL', () => {
    api.update('id', details).subscribe();
    const request = http.expectOne({ method: 'PUT', url: url + '/id' });
    expect(request.request.body).toEqual(details);
    request.flush(details);
  });

  it('deletes by ID and completes on 204', () => {
    let complete = false;
    api.delete('id').subscribe({ complete: () => complete = true });
    http.expectOne({ method: 'DELETE', url: url + '/id' }).flush(null, { status: 204, statusText: 'No Content' });
    expect(complete).toBe(true);
  });

  it('preserves the server status and Problem Details', () => {
    const problem = { status: 409, title: 'Vehicle registration conflict' };
    let failure: HttpErrorResponse | undefined;
    api.create({ ...details, customerId: 'owner' }).subscribe({ error: error => failure = error });
    http.expectOne({ method: 'POST', url }).flush(problem, { status: 409, statusText: 'Conflict' });
    expect(failure).toMatchObject({ status: 409, error: problem });
  });
});
