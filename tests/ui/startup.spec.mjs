import {test, expect} from '@playwright/test';

test('La restauración informa el estado y luego muestra la partida', async ({page}) => {
  let probes=0;
  await page.route('**/api/status?probe=1', async route => {
    if(++probes <= 3) {
      await route.fulfill({status:200, contentType:'application/json',
        body:JSON.stringify({application:'Touchline', restoring:true})});
    } else await route.continue();
  });
  await page.goto('/', {waitUntil:'domcontentloaded'});
  await expect(page.getByRole('heading', {name:'Restaurando la última partida…'})).toBeVisible();
  await expect(page.locator('#content')).toContainText('Club de prueba');
  await expect(page.locator('#content .skeleton')).toHaveCount(0);
});
