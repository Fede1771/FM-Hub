import {writeFile} from 'node:fs/promises';
import {test, expect} from '@playwright/test';
import measure from './probe.cjs';

test('Revisión de panel, planificación y contratos con datos sintéticos', async ({page}, info) => {
  for (const [route, ready] of [['overview', '#content h1'], ['next', '#match-form'], ['performance', '#rating-minutes-chart svg'], ['contracts', '.contract-summary-strip']]) {
    await page.goto('/#' + route);
    await expect(page.locator(ready)).toBeVisible();
    await expect(page.locator('#content')).not.toHaveAttribute('aria-busy', 'true');
    if (route === 'overview') {
      if (info.project.name === 'mobile')
        await page.getByRole('button', {name: 'Abrir navegación', exact: true}).click();
      await page.locator('.appearance-button').click();
      await page.locator('#club-theme-mode').selectOption('custom');
      await page.locator('#club-theme-form input[name=online]').uncheck();
      await page.locator('#club-theme-primary').fill('#ffee00');
      await page.locator('#club-theme-form button[type=submit]').click();
      await expect(page.locator('html')).toHaveAttribute('data-club-theme', 'custom');
      await page.reload();
      await expect(page.locator('html')).toHaveAttribute('data-club-theme', 'custom');
      await expect(page.locator(ready)).toBeVisible();
    }
    if (route === 'next') {
      await expect(page.locator('.fixture-strip article')).toHaveCount(3);
      const select = page.locator('#match-form [name="required"]');
      await select.focus();
      await expect(select).toBeFocused();
      const youth=page.locator('#match-form [name="include_youth"]');
      await youth.focus();
      await youth.press('Space');
      await expect(youth).toBeChecked();
      if(info.project.name==='mobile'){
        const box=await youth.boundingBox();
        expect(box.width).toBeGreaterThanOrEqual(44);
        expect(box.height).toBeGreaterThanOrEqual(44);
      }
    }
    if (route === 'performance') {
      await expect(page.locator('#age-minutes-chart svg')).toBeVisible();
      await expect(page.locator('#content')).toContainText('225 minutos con edad conocida');
    }
    if (route === 'contracts') {
      const cards = page.locator('.contract-summary-pill');
      await expect(cards).toHaveCount(4);
      const states = await cards.evaluateAll(nodes => nodes.map(node => {
        const css = getComputedStyle(node);
        return {
          label: node.querySelector('.loan-pill-title').textContent.trim(),
          color: css.borderTopColor,
          uniform: css.borderTopWidth === css.borderLeftWidth && css.borderTopColor === css.borderLeftColor
        };
      }));
      expect(states.every(state => state.uniform && state.label)).toBe(true);
      expect(new Set(states.map(state => state.color)).size).toBe(4);
    }
    const result = await measure(page);
    const file = info.outputPath(route + '.json');
    await writeFile(file, JSON.stringify(result, null, 2));
    await info.attach(route, {path: file, contentType: 'application/json'});
    await page.screenshot({path: info.outputPath(route + '.png'), fullPage: true});
    expect(result.contrastFails).toEqual([]);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  }
});
