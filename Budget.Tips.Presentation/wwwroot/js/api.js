/**
 * api.js — single source of truth for every server route called from JavaScript.
 * All paths still resolve through window.apiUrl() (defined in _Layout.cshtml) so
 * PathBase prefixing keeps working; this file only centralizes the path strings.
 * Query strings are intentionally NOT built here — callers append their own.
 */
window.btApi = {
    budget: {
        save:           () => window.apiUrl('api/budget/save'),
        overview:       () => window.apiUrl('api/budget/overview'),
        checkExists:    () => window.apiUrl('api/budget/check-exists'),
        accounts:       () => window.apiUrl('api/budget/accounts'),
        wizardDetail:   () => window.apiUrl('api/budget/wizard/detail'),
        rollForward:    () => window.apiUrl('api/budget/rollforward'),
        projects:       () => window.apiUrl('api/budget/projects'),
        submit:         (guid) => window.apiUrl('api/budget/' + encodeURIComponent(guid) + '/submit'),
        cancel:         (guid) => window.apiUrl('api/budget/' + encodeURIComponent(guid) + '/cancel'),
        reviewAction:   (guid) => window.apiUrl('api/budget/' + encodeURIComponent(guid) + '/action'),
        image:          () => window.apiUrl('api/budget/image'),
        attachment:     () => window.apiUrl('api/budget/attachment'),
        comment:        (guid) => window.apiUrl('api/budget/' + encodeURIComponent(guid) + '/comment'),
        sendToAccount:  () => window.apiUrl('api/budget/send-to-account'),
        lockHeartbeat:  () => window.apiUrl('api/budget/lock/heartbeat'),
        lockRelease:    () => window.apiUrl('api/budget/lock/release'),
        requestLines:   (guid) => window.apiUrl('api/budget/request-lines/' + encodeURIComponent(guid)),
    },
    dashboard: {
        summary: () => window.apiUrl('api/dashboard/summary'),
    },
    departments: {
        list:       () => window.apiUrl('api/departments'),
        addCode:    (mapId) => window.apiUrl('api/departments/' + encodeURIComponent(mapId) + '/codes'),
        activeList: () => window.apiUrl('Settings/GetActiveDepartments'),
    },
    projects: {
        list:        () => window.apiUrl('api/projects'),
        byCode:      (code) => window.apiUrl('api/projects/' + encodeURIComponent(code)),
        manage:      () => window.apiUrl('api/projects/manage'),
        previewCode: () => window.apiUrl('api/projects/preview-code'),
        auto:        () => window.apiUrl('api/projects/auto'),
    },
    users: {
        search: () => window.apiUrl('Settings/SearchUsers'),
    },
    mail: {
        data:               () => window.apiUrl('Settings/Mail/Data'),
        templateUpdate:     () => window.apiUrl('Settings/Mail/Template/Update'),
        recipientAdd:       () => window.apiUrl('Settings/Mail/Recipient/Add'),
        recipientSetActive: () => window.apiUrl('Settings/Mail/Recipient/SetActive'),
        recipientDelete:    () => window.apiUrl('Settings/Mail/Recipient/Delete'),
        previewRecipients:  () => window.apiUrl('Settings/Mail/PreviewRecipients'),
    },
    report: {
        startGenerate:     () => window.apiUrl('Report/StartGenerate'),
        progress:          (jobId) => window.apiUrl('Report/Progress/' + encodeURIComponent(jobId)),
        downloadGenerated: (jobId) => window.apiUrl('Report/DownloadGenerated/' + encodeURIComponent(jobId)),
    },
    pages: {
        budgetCreate:     () => window.apiUrl('Budget/Create'),
        budgetEdit:       (guid) => window.apiUrl('Budget/Edit/' + encodeURIComponent(guid)),
        budgetDetail:     (key) => window.apiUrl('Budget/Detail/' + encodeURIComponent(key)),
        departmentDetail: (mapId) => window.apiUrl('Settings/Departments/' + encodeURIComponent(mapId)),
        projectDetail:    (code) => window.apiUrl('Settings/Projects/' + encodeURIComponent(code)),
        projectsList:     () => window.apiUrl('Settings/Projects'),
    },
};
