// Operator shell behaviour: theme persistence, sidebar state, and the Cmd/Ctrl+K search bridge.
// Only UI preferences are stored; no tokens, evidence, RoE content, or credentials.
(function () {
    "use strict";

    var themeKey = "trex.theme";
    var sidebarKey = "trex.sidebar.collapsed";
    var searchRef = null;

    function currentTheme() {
        return document.documentElement.classList.contains("dark")
            || document.documentElement.getAttribute("data-theme") === "dark"
            ? "dark"
            : "light";
    }

    function applyTheme(theme) {
        document.documentElement.classList.toggle("dark", theme === "dark");
        document.documentElement.setAttribute("data-theme", theme);
        try {
            localStorage.setItem(themeKey, theme);
        } catch (error) {
            // Storage can be disabled; the in-page theme still applies.
        }
    }

    function applySidebar() {
        var shell = document.getElementById("operator-shell");
        if (!shell) {
            return;
        }

        var collapsed = false;
        try {
            collapsed = localStorage.getItem(sidebarKey) === "true";
        } catch (error) {
            collapsed = false;
        }

        shell.classList.toggle("sidebar-collapsed", collapsed);
        var toggle = document.querySelector(".sidebar-toggle");
        if (toggle) {
            toggle.setAttribute("aria-expanded", collapsed ? "false" : "true");
        }
    }

    function openSearch() {
        if (searchRef) {
            searchRef.invokeMethodAsync("OpenAsync");
        }
    }

    function focusSearch() {
        var input = document.getElementById("global-search-input");
        if (input) {
            input.focus();
        }
    }

    document.addEventListener("keydown", function (event) {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
            event.preventDefault();
            openSearch();
            return;
        }

        if (event.key === "Escape" && searchRef) {
            var input = document.getElementById("global-search-input");
            if (input) {
                searchRef.invokeMethodAsync("CloseAsync");
            }
        }
    });

    window.trexOperator = {
        registerSearch: function (ref) {
            searchRef = ref;
        },
        openSearch: openSearch,
        focusSearch: focusSearch,
        toggleTheme: function () {
            applyTheme(currentTheme() === "dark" ? "light" : "dark");
        },
        toggleSidebar: function () {
            var shell = document.getElementById("operator-shell");
            if (!shell) {
                return;
            }

            var collapsed = !shell.classList.contains("sidebar-collapsed");
            if (window.matchMedia("(max-width: 900px)").matches) {
                collapsed = false;
                shell.classList.toggle("sidebar-open");
            }

            shell.classList.toggle("sidebar-collapsed", collapsed);
            try {
                localStorage.setItem(sidebarKey, collapsed ? "true" : "false");
            } catch (error) {
                // Ignore storage failures.
            }

            var toggle = document.querySelector(".sidebar-toggle");
            if (toggle) {
                toggle.setAttribute("aria-expanded", collapsed ? "false" : "true");
            }
        }
    };

    applySidebar();
})();
