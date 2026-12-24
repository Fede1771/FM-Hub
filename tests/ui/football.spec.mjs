import {test,expect} from '@playwright/test';

test.beforeEach(async({request},testInfo)=>{
  await request.post('/__test/change',{headers:{'X-FM-App':'1'},data:{career_id:`ui:${testInfo.project.name}:${testInfo.testId}`}});
});
async function ready(page,hash) {
  await page.goto('/#'+hash);
  await expect(page).toHaveTitle('FM Hub · Analizador FM27');
  await expect(page.locator('#content h1')).toBeVisible();
  await expect(page.locator('#content')).not.toHaveAttribute('aria-busy','true');
}
test('próximo partido calcula once y conserva decisiones al navegar',async({page})=>{
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  await ready(page,'next');
  await expect(page.locator('.fixture-strip article')).toHaveCount(3);
  await page.locator('[name="required"]').selectOption('3');
  await page.locator('#match-form button[type="submit"],#match-form>.button').click();
  await expect(page.getByRole('heading',{name:'Reparto de titularidades'})).toBeVisible();
  await expect(page.locator('#content')).toContainText('Jugador 3: 1');
  await page.reload();
  await expect(page.locator('[name="required"] option:checked')).toHaveText('Jugador 3');
  expect(errors).toEqual([]);
});
test('restricciones contradictorias tienen error visible',async({page})=>{
  await ready(page,'next');
  await page.locator('[name="required"]').selectOption('3');
  await page.locator('[name="rested"]').selectOption('3');
  await page.locator('#match-form>.button').click();
  await expect(page.getByRole('alert')).toContainText('contradicción');
});
test('planificar con roles actuales respeta el estilo elegido sin modificar Mi táctica',async({page})=>{
  await ready(page,'next');
  await expect(page.locator('.fixture-strip article')).toHaveCount(3);
  await page.goto('/#current');
  const originalStyle=await page.locator('#current-style').inputValue();
  await page.goto('/#next');
  await page.locator('[name="source"]').selectOption('current');
  await page.locator('#match-form [name="style"]').selectOption('wide');
  const response=page.waitForResponse(r=>r.url().endsWith('/api/matchday')&&r.request().method()==='POST');
  await page.locator('#match-form>.button').click();
  const result=await (await response).json();
  expect(result.style).toBe('wide');
  await expect(page.getByRole('heading',{name:'Reparto de titularidades'})).toBeVisible();
  await page.goto('/#current');
  await expect(page.locator('#current-style')).toHaveValue(originalStyle);
});
test('rendimiento conserva cero y compara períodos al registrar cambio',async({page})=>{
  await ready(page,'performance');
  await expect(page.locator('#performance-chart svg')).toBeVisible();
  await expect(page.locator('#rating-minutes-chart svg')).toBeVisible();
  await expect(page.locator('#age-minutes-chart svg')).toBeVisible();
  await expect(page.locator('#content')).toContainText('225 minutos con edad conocida');
  await expect(page.locator('#content')).toContainText('Faltan al menos 30 informes');
  await expect(page.locator('#content')).toContainText('3/3 informes con xG');
  await page.locator('#performance-form [name="limit"]').selectOption('5');
  await page.locator('#performance-form button').click();
  await expect(page.locator('#rating-minutes-chart svg')).toBeVisible();
  await page.locator('#intervention-form [name="name"]').fill('Prueba táctica');
  await page.locator('#intervention-form [name="date"]').fill('2026-10-08');
  await page.locator('#intervention-form button').click();
  await expect(page.getByRole('heading',{name:/Antes de .*1 partidos/})).toBeVisible();
  await expect(page.getByRole('heading',{name:/Desde .*2 partidos/})).toBeVisible();
  await page.locator('#performance-form [name="limit"]').selectOption('1');
  await page.locator('#performance-form button').click();
  await expect(page.locator('#content')).toContainText('No hay minutos individuales legibles para estos partidos.');
  await expect(page.locator('#rating-minutes-chart')).toHaveCount(0);
});
test('plantilla numerosa muestra notas y cobertura',async({page,request})=>{
  await request.post('/__test/change',{headers:{'X-FM-App':'1'},data:{dense:true}});
  await ready(page,'performance');
  await expect(page.locator('#rating-minutes-chart svg')).toBeVisible();
  await expect(page.locator('#content')).toContainText('La cobertura mínima de 11 jugadores por partido está completa.');
  const chart=await page.evaluate(()=>{
    const option=echarts.getInstanceByDom(document.getElementById('rating-minutes-chart')).getOption();
    return {points:option.series[0].data.length,small:option.series[0].symbolSize(null,{data:{ratingSample:1}}),
      large:option.series[0].symbolSize(null,{data:{ratingSample:3}})};
  });
  expect(chart.points).toBe(26);
  expect(chart.large).toBeGreaterThan(chart.small);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize().width+1);
});
test('calendario ilegible deja explícito el límite de los informes',async({page,request})=>{
  await request.post('/__test/change',{headers:{'X-FM-App':'1'},data:{fixturesUnavailable:true}});
  await ready(page,'performance');
  await expect(page.locator('#content')).toContainText('No se pudo leer el calendario de esta partida.');
  await expect(page.locator('#content')).toContainText('no se pueden vincular con seguridad');
  await expect(page.locator('#content')).toContainText('Sin partidos filtrados para medir cobertura.');
  await expect(page.locator('#rating-minutes-chart')).toHaveCount(0);
});
test('mercado filtra, guarda columnas y respeta presupuesto conjunto',async({page})=>{
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  await ready(page,'scouting');
  await expect(page.locator('#market-grid .tabulator-row').first()).toBeVisible();
  await page.locator('[data-grid-column="club_name"]').uncheck();
  await page.locator('#market-preset-form [name="name"]').fill('Sub-30');
  await page.locator('#market-preset-form button').click();
  await expect(page.getByRole('button',{name:'Sub-30',exact:true})).toBeVisible();
  await page.locator('#recruit-form [name="budget"]').fill('2200');
  await page.locator('#recruit-form [name="wage_budget"]').fill('200');
  await page.locator('#recruit-form [name="positions"]').selectOption(['MC','DC']);
  await page.locator('#recruit-form>.button').click();
  await expect(page.getByRole('heading',{name:'Resultado del plan de mercado'})).toBeVisible();
  await expect(page.locator('#content')).toContainText('Óptimo dentro del modelo');
  expect(errors).toEqual([]);
});
test('comparación e historial incluyen gráficos y no generan errores',async({page})=>{
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  await ready(page,'comparison');
  await expect(page.locator('#role-radar svg')).toBeVisible();
  await page.goto('/#history');
  await expect(page.locator('#attribute-zoom-chart svg')).toBeVisible();
  expect(errors).toEqual([]);
});
test('cambiar carrera no hereda planes y rechaza solicitudes antiguas',async({page,request})=>{
  await ready(page,'next');
  const data=await (await request.get('/api/data')).json();
  await request.post('/__test/change',{headers:{'X-FM-App':'1'},data:{id:'new-save',career_id:'other-career'}});
  const r=await request.post('/api/matchday',{headers:{'X-FM-App':'1'},data:{dataset_id:data.id,career_id:data.career_id}});
  expect(r.status()).toBe(409);
  await page.reload();
  await expect(page.locator('[name="required"] option:checked')).toHaveCount(0);
  await expect(page.locator('#content')).not.toContainText('Reparto de titularidades');
});
test('pantallas nuevas mantienen el ancho de la ventana',async({page})=>{
  for(const hash of ['next','performance','scouting']) {
    await ready(page,hash);
    if(hash==='scouting')await expect(page.locator('#market-grid .tabulator-row').first()).toBeVisible();
    if(hash==='performance')await expect(page.locator('#performance-chart svg')).toBeVisible();
    if(hash==='next')await expect(page.locator('.fixture-strip article')).toHaveCount(3);
    const size=await page.evaluate(()=>({page:document.documentElement.scrollWidth,viewport:innerWidth}));
    expect(size.page).toBeLessThanOrEqual(size.viewport+1);
  }
});
test('tablas avanzadas de plantilla y contratos filtran sin errores',async({page})=>{
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  for(const hash of ['squad','contracts']) {
    await ready(page,hash);
    if(await page.locator('#advanced-roster').getAttribute('open')===null)await page.locator('#advanced-roster summary').click();
    await expect(page.locator('#advanced-roster .tabulator-row').first()).toBeVisible();
    const input=page.locator('#advanced-roster .tabulator-col[tabulator-field="name"] input');
    await input.fill('Jugador 3');
    await expect(page.locator('#advanced-roster .tabulator-row')).toHaveCount(1);
  }
  expect(errors).toEqual([]);
});
