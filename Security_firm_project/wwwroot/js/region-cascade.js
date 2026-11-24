/**
 * Region → Zone → Property cascade.
 * Markup: selects with data-cascade="region|zone|property" sharing data-cascade-group="…".
 * Zone options: <option value="id" data-region="regionId|0">…
 * Property options: <option value="id" data-zone="zoneId|0" data-region="regionId|0">…
 * region "" = all; region "0" = unassigned; zone "" = all in region; zone "0" = standalone.
 */
(function (global) {
  function applyGroup(root) {
    var region = root.querySelector('[data-cascade="region"]');
    var zone = root.querySelector('[data-cascade="zone"]');
    var property = root.querySelector('[data-cascade="property"]');
    if (!zone && !property) return;

    function filterOptions(select, pred) {
      if (!select) return;
      var keep = select.value;
      Array.prototype.forEach.call(select.options, function (o) {
        if (!o.value) { o.hidden = false; o.disabled = false; return; }
        var show = pred(o);
        o.hidden = !show;
        o.disabled = !show;
      });
      if (select.selectedOptions[0] && select.selectedOptions[0].disabled) select.value = "";
      else if (keep && select.querySelector('option[value="' + keep + '"]:not([disabled])')) select.value = keep;
    }

    function refresh() {
      var r = region ? region.value : "";
      filterOptions(zone, function (o) {
        if (r === "") return true;
        var zr = o.getAttribute("data-region") || "0";
        return zr === r;
      });
      var z = zone ? zone.value : "";
      filterOptions(property, function (o) {
        var oz = o.getAttribute("data-zone") || "0";
        var or = o.getAttribute("data-region") || "0";
        if (z !== "") return oz === z;
        if (r === "") return true;
        return or === r;
      });
    }

    if (region) region.addEventListener("change", function () {
      if (zone) zone.value = "";
      if (property) property.value = "";
      refresh();
    });
    if (zone) zone.addEventListener("change", function () {
      if (property) {
        var o = zone.selectedOptions[0];
        if (o && o.value && region && o.getAttribute("data-region") != null)
          region.value = o.getAttribute("data-region") || "0";
        property.value = "";
      }
      refresh();
    });
    if (property) property.addEventListener("change", function () {
      var o = property.selectedOptions[0];
      if (!o || !o.value) return;
      if (zone && o.getAttribute("data-zone") != null) zone.value = o.getAttribute("data-zone") || "0";
      if (region && o.getAttribute("data-region") != null) region.value = o.getAttribute("data-region") || "0";
      refresh();
    });
    refresh();
  }

  function init(scope) {
    var root = scope || document;
    var seen = {};
    root.querySelectorAll("[data-cascade-group]").forEach(function (el) {
      var g = el.getAttribute("data-cascade-group");
      if (!g || seen[g]) return;
      seen[g] = true;
      var groupRoot = el.closest("form") || el.parentElement || root;
      // Prefer the nearest ancestor that contains all three, else the form.
      var holder = el;
      while (holder && holder !== document.body) {
        if (holder.querySelectorAll('[data-cascade-group="' + g + '"]').length >= 1 &&
            (holder.querySelector('[data-cascade="property"]') || holder.querySelector('[data-cascade="zone"]'))) {
          applyGroup(holder);
          break;
        }
        holder = holder.parentElement;
      }
    });
  }

  global.RegionCascade = { init: init, applyGroup: applyGroup };
  document.addEventListener("DOMContentLoaded", function () { init(document); });
})(window);
