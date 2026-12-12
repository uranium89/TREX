// Local, dependency-free pan/zoom for the SVG graph canvases. No external requests.
(function () {
    "use strict";

    function update(el, state) {
        var group = el.querySelector("[data-graph-transform]");
        if (group) {
            group.setAttribute(
                "transform",
                "translate(" + state.x + "," + state.y + ") scale(" + state.k + ")");
        }

        var viewport = el.querySelector(".graph-viewport");
        var svg = el.querySelector("[data-graph-canvas]");
        if (viewport && svg) {
            var width = Number(svg.getAttribute("data-base-width") || 800);
            var height = Number(svg.getAttribute("data-base-height") || 600);
            viewport.setAttribute("x", String(-state.x / state.k));
            viewport.setAttribute("y", String(-state.y / state.k));
            viewport.setAttribute("width", String(width / state.k));
            viewport.setAttribute("height", String(height / state.k));
        }
    }

    function enhance(el) {
        if (!el || el.__trexGraph) {
            return;
        }

        var svg = el.querySelector("[data-graph-canvas]");
        if (!svg) {
            return;
        }

        var state = { x: 0, y: 0, k: 1 };
        el.__trexGraph = state;

        svg.addEventListener("wheel", function (event) {
            event.preventDefault();
            var factor = event.deltaY < 0 ? 1.12 : 0.89;
            state.k = Math.min(3.5, Math.max(0.3, state.k * factor));
            update(el, state);
        }, { passive: false });

        var dragging = false;
        var start = null;
        svg.addEventListener("pointerdown", function (event) {
            if (event.target.closest(".graph-node")) {
                return;
            }
            dragging = true;
            start = { x: event.clientX - state.x, y: event.clientY - state.y };
            svg.setPointerCapture(event.pointerId);
        });
        svg.addEventListener("pointermove", function (event) {
            if (!dragging) {
                return;
            }
            state.x = event.clientX - start.x;
            state.y = event.clientY - start.y;
            update(el, state);
        });
        svg.addEventListener("pointerup", function () {
            dragging = false;
        });
        svg.addEventListener("pointercancel", function () {
            dragging = false;
        });

        update(el, state);
    }

    window.trexGraph = {
        enhance: enhance,
        zoom: function (el, factor) {
            var state = el && el.__trexGraph;
            if (!state) {
                return;
            }
            state.k = Math.min(3.5, Math.max(0.3, state.k * factor));
            update(el, state);
        },
        fit: function (el) {
            var state = el && el.__trexGraph;
            if (!state) {
                return;
            }
            state.x = 0;
            state.y = 0;
            state.k = 1;
            update(el, state);
        }
    };
})();
