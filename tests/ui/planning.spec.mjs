import {test,expect} from '@playwright/test';
test.beforeEach(async({request},info)=>{
  await request.post('/__test/change',{headers:{'X-FM-App':'1'},data:{career_id:`planner:${info.project.name}:${info.testId}`}});
});

for(const kind of ['match','market']) {
  test(`${kind}: tiempo agotado ofrece reintento y conserva restricciones`,async({page},info)=>{
    const path=kind==='match'?'/api/matchday':'/api/market/plan';
    const form=kind==='match'?'#match-form':'#recruit-form';
    let releaseAudit;
    const auditReleased=new Promise(resolve=>releaseAudit=resolve);
    await page.route('**/api/current-tactic',async route=>{
      const response=await route.fetch();
      await auditReleased;
      await route.fulfill({response});
    });
    await page.goto('/#'+(kind==='match'?'next':'scouting'));
    await expect(page.locator(form)).toBeVisible();
    if(kind==='match')await expect(page.locator('.fixture-strip article')).toHaveCount(3);
    else await expect(page.locator('#market-grid .tabulator-row').first()).toBeVisible();
    if(kind==='match')await page.locator(form+' [name="required"]').selectOption('3');
    else await page.locator(form+' [name="budget"]').fill('2200');
    let first=true;const bodies=[];
    await page.route('**'+path,async route=>{
      bodies.push(route.request().postDataJSON());
      if(first){first=false;await route.fulfill({status:408,contentType:'application/json',body:JSON.stringify({error:'No se encontró una solución en el tiempo disponible. No se demostró que sea imposible.',code:'solver_timeout',retryable:true,retry_time_limit_seconds:30})});}
      else await route.continue();
    });
    await page.locator(form+' > button.primary').click();
    await expect(page.getByRole('alert')).toContainText('No se demostró');
    await expect(page.getByRole('alert')).toBeInViewport();
    await expect(page.getByRole('alert')).toBeFocused();
    // A late background audit rerenders the page. Keyboard focus must survive it.
    const oldNotice=await page.getByRole('alert').elementHandle();
    releaseAudit();
    await expect.poll(()=>oldNotice.evaluate(node=>node.isConnected)).toBe(false);
    await expect(page.getByRole('alert')).toBeFocused();
    if(kind==='match'){expect(bodies[0].required).toEqual([3]);await expect(page.locator(form+' [name="required"]')).toHaveValues(['3']);}
    await page.screenshot({path:info.outputPath(`planning-timeout-${kind}.png`),fullPage:true});
    await page.getByRole('button',{name:'Reintentar con 30 segundos',exact:true}).click();
    if(kind==='match')await expect(page.getByRole('heading',{name:'Reparto de titularidades'})).toBeVisible();
    else await expect(page.locator('#content')).toContainText('Mejora del once');
    expect(bodies).toHaveLength(2);expect(bodies[1].time_limit_seconds).toBe(30);
    if(kind==='match')expect(bodies[1].required).toEqual([3]);
    else expect(bodies[1].budget).toBe(2200);
    await expect(page.getByRole('button',{name:'Reintentar con 30 segundos',exact:true})).toHaveCount(0);
  });
}

test('imposibilidad y límite de 30 segundos no ofrecen más tiempo',async({page})=>{
  await page.goto('/#next');await expect(page.locator('#match-form')).toBeVisible();
  for(const response of [
    {status:400,body:{error:'No hay un plan compatible con las restricciones.',code:'solver_infeasible',retryable:false}},
    {status:408,body:{error:'No se pudo resolver en 30 segundos. Revisá las restricciones.',code:'solver_timeout',retryable:false,retry_time_limit_seconds:null}}
  ]) {
    await page.route('**/api/matchday',route=>route.fulfill({status:response.status,contentType:'application/json',body:JSON.stringify(response.body)}));
    await page.locator('#match-form > button.primary').click();
    await expect(page.getByRole('alert')).toContainText(response.body.error);
    await expect(page.getByRole('button',{name:'Reintentar con 30 segundos',exact:true})).toHaveCount(0);
    await page.unroute('**/api/matchday');
  }
});
