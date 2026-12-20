import { test as base, expect } from '@playwright/test';
import { authTest } from './auth-api.fixture';

const id = '00000000-0000-4000-8000-000000000301';
const tech = '00000000-0000-4000-8000-000000000302';
const revision = '00000000-0000-4000-8000-000000000303';
const managerGrants = ['read','assign','authorize','inspect','correct','close','cancel','issue','return'].map(x=>'work-execution.'+x);
const technicianGrants = ['read','progress','record'].map(x=>'work-execution.'+x);

const test = authTest.extend<{work: {calls: string[]; failNext: number; row: {state:string; technicianId:string|null}}}>({
  work: [async ({context,baseURL,auth},use) => {
    const origin = new URL(baseURL!).origin;
    const row = {id,orderId:'order',orderNumber:'RO-SYNTH',state:'Ready',technicianId:tech,
      authorizationId:'auth',version:'AAAAAAAAAAA='};
    const fixture = {calls:[] as string[],failNext:0,row};
    const unexpected: string[] = [];
    auth.employee = {...auth.employee!,userId:'manager',permissions:['workspace.read','account.self',...managerGrants]};
    await context.route('**/*', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname;
      if (url.origin !== origin) { unexpected.push('off-origin'); return route.abort('blockedbyclient'); }
      if (path.startsWith('/api/v1/auth/')) return route.fallback();
      if (!path.startsWith('/api/')) return req.method() === 'GET' ? route.continue() : route.abort();
      fixture.calls.push(req.method() + ' ' + path);
      const problem = (status:number) => route.fulfill({status,contentType:'application/problem+json',json:{status,title:'Synthetic failure'}});
      const detail = () => ({execution:row,tasks:[],records:[],history:[],stock:[]});
      if (req.method()==='GET' && path==='/api/v1/work-executions')
        return route.fulfill({json:{items:[row],pageNumber:1,pageSize:10,totalCount:1}});
      if (req.method()==='GET' && path==='/api/v1/work-executions/'+id) return route.fulfill({json:detail()});
      if (req.method()==='GET' && path==='/api/v1/work-executions/'+id+'/authorization-history')
        return route.fulfill({json:[{id:'authorization',estimateId:'estimate',revisionId:revision,actorId:'manager',
          method:'Phone',verifiedAtUtc:'2026-01-01T12:00:00Z',recordedAtUtc:'2026-01-01T12:01:00Z'}]});
      if (req.method()==='GET' && path==='/api/v1/work-executions/technicians')
        return route.fulfill({json:{items:[{id:tech,displayName:'Synthetic technician'}],pageNumber:1,pageSize:10,totalCount:1}});
      if (req.method()==='GET' && path==='/api/v1/estimates')
        return route.fulfill({json:{items:[{id:'estimate',repairOrderId:'order',status:'Approved',currentRevision:{id:revision,sequence:1}}],totalCount:1}});
      if (req.method()==='POST' && path.startsWith('/api/v1/work-executions/'+id+'/')) {
        if (!(await req.allHeaders())['idempotency-key'] || req.postDataJSON()?.version !== row.version) return problem(409);
        if (fixture.failNext) { const status=fixture.failNext; fixture.failNext=0; return problem(status); }
        const action = path.split('/').pop();
        if (action==='assign') {
          if (req.postDataJSON().technicianId!==tech) return problem(400);
          row.technicianId=tech;
        } else if (action==='authorize') {
          if (req.postDataJSON().revisionId!==revision) return problem(409);
        } else if (action==='start') row.state='InProgress';
        else if (action==='request-completion') row.state='AwaitingInspection';
        else if (action==='inspect-approve') row.state='Completed';
        else { unexpected.push('command '+action); return route.abort('blockedbyclient'); }
        return route.fulfill({json:detail()});
      }
      unexpected.push(req.method()+' '+path); return route.abort('blockedbyclient');
    });
    await use(fixture);
    expect(unexpected).toEqual([]);
  }, {auto:true}]
});

test('manager binds authorization to current revision and retains input on conflict', async ({page,work}) => {
  page.on('dialog', d=>d.accept());
  await page.goto('/work-executions');
  await page.getByRole('button',{name:'RO-SYNTH'}).click();
  await expect(page.getByText('Revision '+revision,{exact:false})).toBeVisible();
  await page.getByRole('button',{name:'Authorize scope'}).click();
  await page.getByLabel('Approved revision').selectOption(revision);
  await page.getByLabel('Controlled reference').fill('SYNTH-REF');
  await page.getByLabel('Verified local time').fill('2026-01-01T12:00');
  work.failNext=409;
  await page.getByRole('button',{name:'Confirm authorize'}).click();
  await expect(page.getByRole('alert')).toContainText('Refresh');
  await expect(page.getByLabel('Controlled reference')).toHaveValue('SYNTH-REF');
  await page.getByRole('button',{name:'Confirm authorize'}).click();
  await expect(page.getByText('Action completed.', { exact: true })).toBeVisible();
  expect(work.calls.filter(x=>x.endsWith('/authorize'))).toHaveLength(2);
});

test('assigned technician sees progress without manager controls and can request completion', async ({page,auth,work}) => {
  auth.employee={...auth.employee!,userId:tech,permissions:['workspace.read','account.self',...technicianGrants]};
  work.row.state='InProgress';
  await page.goto('/work-executions');
  await page.getByRole('button',{name:'RO-SYNTH'}).click();
  await expect(page.getByRole('button',{name:'Record work'})).toBeVisible();
  await expect(page.getByRole('button',{name:'Authorize scope'})).toHaveCount(0);
  await expect(page.getByRole('button',{name:'Approve inspection'})).toHaveCount(0);
  await page.getByRole('button',{name:'Request completion'}).click();
  await page.getByRole('button',{name:'Confirm request-completion'}).click();
  await expect(page.getByRole('heading',{name:/AwaitingInspection/})).toBeVisible();
});

test('mobile keyboard assignment and independent inspection controls', async ({page,work}) => {
  await page.setViewportSize({width:390,height:844}); work.row.state='AwaitingInspection';
  await page.goto('/work-executions');
  const row=page.getByRole('button',{name:'RO-SYNTH'}); await row.focus(); await page.keyboard.press('Enter');
  const approve=page.getByRole('button',{name:'Approve inspection'});
  await expect(approve).toBeVisible(); await approve.focus(); await page.keyboard.press('Enter');
  await expect(page.getByRole('button',{name:'Confirm inspect-approve'})).toBeVisible();
  await page.getByRole('button',{name:'Cancel',exact:true}).click();
  await expect(approve).toBeVisible();
});
