const {readFileSync} = require('node:fs');
const {resolve} = require('node:path');

// Resolve once, before launching browsers. Missing dependencies must fail the review.
const probe = resolve(process.env.UNSLOP_DOM_PROBE ||
    require.resolve('unslop-anything/skills/unslop-anything/scripts/dom-probe.js'));
const source = readFileSync(probe, 'utf8');

module.exports = async function measure(page) {
    await page.evaluate(() => document.fonts.ready);
    // Playwright evaluates the local script without weakening the site's CSP.
    await page.evaluate(source);
    const minTarget = page.viewportSize().width <= 760 ? 44 : 24;
    const result = await page.evaluate(minTarget =>
        window.unslopProbe({minTarget, vocab: ['TBD', 'Lorem ipsum']}), minTarget);
    if (!Number.isInteger(result?.contrastFailTotal) || !result.sizes)
        throw new Error('Respuesta incompleta de dom-probe.js');
    return {minTarget, ...result};
};
