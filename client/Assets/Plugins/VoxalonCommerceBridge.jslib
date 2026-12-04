mergeInto(LibraryManager.library, {
    VoxalonCommerceConfigure: function(clusterId, sessionApiUrl, credential) {
        if (window.VoxalonCommerce) {
            window.VoxalonCommerce.configure(
                UTF8ToString(clusterId), UTF8ToString(sessionApiUrl), UTF8ToString(credential));
        }
    }
});
