import {test, expect} from '@playwright/test';

test('Fluent Icons cargan geometría y conservan nombres accesibles', async ({page}, testInfo) => {
  const errors=[];
  page.on('pageerror', e=>errors.push(e.message));
  await page.goto('/#overview');
  await expect(page.locator('#content h1')).toBeVisible();
  const sidebar=page.locator('#sidebar');
  if (testInfo.project.name==='desktop') {
    await expect(sidebar.getByRole('button',{name:'Cerrar navegación',exact:true})).toBeHidden();
    await expect(page.getByRole('button',{name:'Abrir navegación',exact:true})).toBeHidden();
  }
  if (testInfo.project.name==='mobile') await page.getByRole('button',{name:'Abrir navegación',exact:true}).click();
  const navigation=sidebar.locator('#nav svg.fluent-icon');
  await expect(navigation).toHaveCount(16);
  await expect(sidebar.getByRole('link',{name:'Cuerpo técnico',exact:true})).toBeVisible();
  await expect(sidebar.getByRole('link',{name:'Lectura en vivo',exact:true})).toBeVisible();
  await expect.poll(()=>navigation.evaluateAll(icons=>icons.every(svg=>{
    const box=svg.getBBox();
    return box.width>0 && box.height>0 && svg.getAttribute('aria-hidden')==='true';
  }))).toBe(true);
  await expect(page.getByRole('button',{name:'Importar partida', exact:true})).toHaveAccessibleName('Importar partida');
  expect(errors).toEqual([]);
  if (testInfo.project.name==='mobile') await sidebar.getByRole('button',{name:'Cerrar navegación',exact:true}).click();
  await page.screenshot({path:testInfo.outputPath('fluent.png'), fullPage:true});
});

test('cargar táctica guardada reemplaza una revisión anterior en curso', async ({page}) => {
  await page.goto('/#current');
  await expect(page.locator('#current-result')).toBeVisible();
  await page.locator('#current-name').fill('Edición anterior');
  await page.locator('#current-name').dispatchEvent('change');
  let requests=0;
  await page.route('**/api/current-tactic',async route=>{
    const number=++requests;
    if(number===1) await new Promise(resolve=>setTimeout(resolve,500));
    try { await route.continue(); } catch(error) {
      if(!route.request().failure()) throw error;
    }
  });
  await page.locator('[data-action="audit-current"]').first().click();
  await expect.poll(()=>requests).toBe(1);
  await page.locator('[data-action="load-stored-current"]').first().click();
  await expect.poll(()=>requests).toBe(2);
  await expect(page.locator('#current-result h2')).toContainText('Plan personalizado');
  await expect(page.locator('#content')).not.toContainText('Revisión de Edición anterior');
});
