/** Units of the exported metrics, written the way people say them. */

import { bytes, decimal, ms, number } from './format.js';

const UNIT_NAMES = { By: 'bytes', s: 'seconds', ms: 'milliseconds', 1: 'ratio', '%': 'percent' };

/**
 * The unit of an instrument as people say it: 'By' is bytes, '{entity}' is a count, '{change}/s' is count per second.
 *
 * @param {string} unit The unit as OpenTelemetry writes it.
 * @returns {string} The name, empty if there is no unit.
 */
export function unitName(unit) {
  if (!unit) {
    return '';
  }

  const slash = unit.indexOf('/');
  if (slash > 0) {
    return `${unitName(unit.slice(0, slash)) || 'count'} per ${unitName(unit.slice(slash + 1)).replace(/s$/, '')}`;
  }

  if (UNIT_NAMES[unit]) {
    return UNIT_NAMES[unit];
  }

  return unit.startsWith('{') ? 'count' : unit;
}

/**
 * Formats a measured value the way its unit asks for: bytes as sizes, seconds as milliseconds.
 *
 * @param {string} unit The unit as OpenTelemetry writes it.
 * @param {number} value The value.
 * @returns {string} The text.
 */
export function formatValue(unit, value) {
  if (unit === 'By') {
    return bytes(value);
  }

  if (unit === 's') {
    return ms(value * 1000);
  }

  if (unit === '1') {
    return decimal(value);
  }

  const text = Number.isInteger(value) ? number(value) : decimal(value);
  return unit?.endsWith('/s') ? `${text}/s` : text;
}

/**
 * One line that sums up the series of a metric: the value of a single series, the amount of several, or the average of a histogram.
 *
 * @param {{ series: object[], type: string, unit: string }} metric The metric as the server describes it.
 * @returns {string} The text, empty if the metric has no series.
 */
export function summarize(metric) {
  const { series, type, unit } = metric;
  if (series.length === 0) {
    return '';
  }

  if (type === 'histogram') {
    const count = series.reduce((total, item) => total + item.count, 0);
    const sum = series.reduce((total, item) => total + item.sum, 0);
    return `${number(count)} values, ${formatValue(unit, count === 0 ? 0 : sum / count)} on average`;
  }

  return series.length === 1 ? formatValue(unit, series[0].value) : `${series.length} series`;
}
