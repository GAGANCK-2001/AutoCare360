import { test as base } from './customer-api.fixture';
import { expect } from '@playwright/test';
import type { Route } from '@playwright/test';

const id = '00000000-0000-4000-8000-000000000201';
const tech = '00000000-0000-4000-8000-000000000202';
const revision = '00000000-0000-4000-8000-000000000203';
const row = {id,orderId:'order',orderNumber:'RO-00000001',state:'Ready',technicianId:null,authorizationId:null,version:'AAAAAAAAAAA='};
const detail = {execution:row,tasks:[],records:[],history:[],stock:[]};
const test = base.extend<{ work: string[] }>({
  work: [async ({context,baseURL,auth},use) => {
    auth.employee = {...auth.employee!,userId:'manager',permissions:['workspace.read','account.self','work-execution.read','work-execution.assign','work-execution.authorize']};
    const calls: string[] = [], unexpected: string[] = [];
    await context.route('**/api/v1/**',async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname;
      if (url.origin !== new URL(baseURL!).origin) { unexpected.push('external'); return route.abort(); }
      if (path.startsWith('/api/v1/auth/')) return route.fallback();
      calls.push(path);
      const reply = (json: unknown) => route.fulfill({json});
      const fail = () => route.fulfill({status:409,contentType:'application/problem+json',json:{status:409}});
      if (req.method() === 'GET' && path === '/api/v1/work-executions') return reply({items:[row],pageNumber:1,pageSize:10,totalCount:1});
      if (req.method() === 'GET' && path === '/api/v1/work-executions/' + id) return reply(detail);
      if (req.method() === 'GET' && path.endsWith('/authorization-history')) return reply([{id:'auth',estimateId:'estimate',revisionId:revision,actorId:'manager',method:'Phone',verifiedAtUtc:'2026-01-01T12:00:00Z'}]);
      if (req.method() === 'GET' && path.endsWith('/technicians')) return reply({items:[{id:tech,displayName:'Synthetic technician'}],pageNumber:1,pageSize:10,totalCount:1});
      if (req.method() === 'POST' && path.endsWith('/assign')) {
        const body = req.postDataJSON();
        if (body.technicianId !== tech || !(await req.allHeaders())['idempotency-key']) return fail();
        row.technicianId = tech; return reply(detail);
      }
      unexpected.push(req.method() + ' ' + path); return route.abort('blockedbyclient');
    });
    await use(calls);
    expect(unexpected).toEqual([]);
  }, {auto:true}]
});
test('manager selects a scoped technician and sees revision history', async ({page,work}) => {
  page.on('dialog', d => d.accept());
  await page.goto('/work-executions');
  await page.getByRole('button',{name:'RO-00000001'}).click();
  await expect(page.getByText('Revision ' + revision,{exact:false})).toBeVisible();
  await page.getByRole('button',{name:'Assign technician'}).click();
  await page.getByLabel('Technician',{exact:true}).selectOption(tech);
  await page.getByLabel('Reason').fill('Synthetic assignment');
  await page.getByRole('button',{name:'Confirm assign'}).click();
  await expect(page.getByText('Action completed.')).toBeVisible();
  expect(work).toContain('/api/v1/work-executions/technicians');
});
test('mobile keyboard access to work detail', async ({page}) => {
  await page.setViewportSize({width:390,height:844});
  await page.goto('/work-executions');
  const button = page.getByRole('button',{name:'RO-00000001'});
  await button.focus(); await page.keyboard.press('Enter');
  await expect(page.getByRole('heading',{name:/RO-00000001/})).toBeVisible();
});
