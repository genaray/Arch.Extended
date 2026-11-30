/**
 * Formatting of numbers, texts and measured values for display. Always the same locale, so numbers look alike on every machine.
 * The first half formats plain numbers, the second half the values of the exported metrics, which carry a unit.
 */

const BYTE_UNITS = ['B', 'KiB', 'MiB', 'GiB', 'TiB'];

/**
 * A size in bytes with the largest binary unit that keeps the value above one, for example '12.5 KiB'.
 *
 * @param {number} value The size in bytes.
 * @returns {string} The text.
 */
export function bytes(value) {
  let amount = value;
  let unit = 0;
  while (Math.abs(amount) >= 1024 && unit < BYTE_UNITS.length - 1) {
    amount /= 1024;
    unit++;
  }

  return unit === 0 ? `${Math.round(amount)} B` : `${amount.toFixed(amount >= 100 ? 0 : 1)} ${BYTE_UNITS[unit]}`;
}

/**
 * Milliseconds with as many digits as are worth reading: the larger the value, the fewer decimals.
 *
 * @param {number} value The time in milliseconds.
 * @returns {string} The text, for example '0.250 ms' or '120 ms'.
 */
export function ms(value) {
  if (value === 0) {
    return '0 ms';
  }

  const digits = value >= 100 ? 0 : value >= 10 ? 1 : value >= 1 ? 2 : 3;
  return `${value.toFixed(digits)} ms`;
}

/**
 * A ratio as percent. Small values get a decimal so that 0.4 percent is not shown as 0.
 *
 * @param {number} ratio A ratio, one is 100 percent.
 * @returns {string} The text, for example '3.5%'.
 */
export function percent(ratio) {
  const value = ratio * 100;
  return `${value.toFixed(value < 10 && value > 0 ? 1 : 0)}%`;
}

/**
 * A number rounded to an integer with thousands separators.
 *
 * @param {number} value The number.
 * @returns {string} The text, for example '12,345'.
 */
export function number(value) {
  return Math.round(value).toLocaleString('en-US');
}

/**
 * A number with a fixed amount of decimals.
 *
 * @param {number} value The number.
 * @param {number} [digits=2] How many decimals.
 * @returns {string} The text.
 */
export function decimal(value, digits = 2) {
  return value.toFixed(digits);
}

/**
 * A count with its noun in the right form.
 *
 * @param {number} count How many there are.
 * @param {string} singular The noun for exactly one.
 * @param {string} [pluralForm] The noun for any other amount, the singular with an s by default.
 * @returns {string} The text, for example '1 chunk' or '3,000 entities'.
 */
export function plural(count, singular, pluralForm = `${singular}s`) {
  return `${number(count)} ${count === 1 ? singular : pluralForm}`;
}

/**
 * Shortens a text at its end with an ellipsis so that it is at most as long as wanted.
 *
 * @param {string} text The text.
 * @param {number} length The most characters the result may have, the ellipsis included.
 * @returns {string} The text, cut if it was longer.
 */
export function clipEnd(text, length) {
  return text.length > length ? `${text.slice(0, Math.max(1, length - 1))}…` : text;
}

/**
 * Shortens a name in the middle, so 'JobScheduler worker 4' and 'JobScheduler worker 5' stay apart.
 *
 * @param {string} text The text.
 * @param {number} length The most characters the result may have, the ellipsis included.
 * @returns {string} The text, cut if it was longer.
 */
export function clipMiddle(text, length) {
  if (text.length <= length) {
    return text;
  }

  const tail = Math.ceil((length - 1) / 2);
  const head = length - 1 - tail;
  return `${text.slice(0, head)}…${text.slice(text.length - tail)}`;
}

/**
 * How long ago something was, the way people say it: 'just now', '12 s ago', '3 min ago'.
 *
 * @param {number} milliseconds The time that has passed.
 * @returns {string} The text.
 */
export function ago(milliseconds) {
  const seconds = Math.max(0, Math.round(milliseconds / 1000));
  if (seconds < 2) {
    return 'just now';
  }

  if (seconds < 60) {
    return `${seconds} s ago`;
  }

  const minutes = Math.floor(seconds / 60);
  return minutes < 60 ? `${minutes} min ago` : `${Math.floor(minutes / 60)} h ago`;
}

// ---- Metrics with a unit ----------------------------------------------------------------------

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
