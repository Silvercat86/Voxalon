mergeInto(LibraryManager.library, {
    VoxalonInputCapabilities: function() {
        if (!window.VoxalonInputState) {
            var state = { touch: false, keyboard: false };
            window.VoxalonInputState = state;
            var inGameCanvas = function(event) {
                return event.target && event.target.tagName === 'CANVAS';
            };
            window.addEventListener('pointerdown', function(event) {
                if (event.pointerType === 'touch' && inGameCanvas(event)) state.touch = true;
            }, true);
            window.addEventListener('touchstart', function(event) {
                if (inGameCanvas(event)) state.touch = true;
            }, true);
            window.addEventListener('keydown', function(event) {
                var target = event.target;
                if (event.isComposing || target && (target.isContentEditable ||
                    /^(INPUT|TEXTAREA|SELECT)$/.test(target.tagName))) return;
                state.keyboard = true;
            }, true);
        }
        var coarse = window.matchMedia && window.matchMedia('(pointer: coarse)').matches;
        var fine = window.matchMedia && window.matchMedia('(pointer: fine)').matches;
        var touch = navigator.maxTouchPoints > 0;
        return (coarse ? 1 : 0) | (fine ? 2 : 0) | (touch ? 4 : 0);
    },
    VoxalonInputActivity: function() {
        var state = window.VoxalonInputState;
        if (!state) return 0;
        var result = (state.touch ? 1 : 0) | (state.keyboard ? 2 : 0);
        state.touch = false;
        state.keyboard = false;
        return result;
    }
});
