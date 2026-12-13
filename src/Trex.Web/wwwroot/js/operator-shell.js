// Operator shell behaviour: theme persistence and the Cmd/Ctrl+K search bridge.
// Only UI preferences are stored; no tokens, evidence, RoE content, or credentials.
(function () {
    "use strict";

    var themeKey = "trex.theme";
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

    function openSearch() {
        if (searchRef) {
            searchRef.invokeMethodAsync("OpenAsync");
        }
    }

    document.addEventListener("keydown", function (event) {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
            event.preventDefault();
            openSearch();
        }
    });

    window.trexOperator = {
        registerSearch: function (ref) {
            searchRef = ref;
        },
        openSearch: openSearch,
        toggleTheme: function () {
            applyTheme(currentTheme() === "dark" ? "light" : "dark");
        }
    };
})();
