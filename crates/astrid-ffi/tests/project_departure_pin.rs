//! Somebody taken out of a project loses its lists, on a device that was offline when it happened -
//! task `4842c482` (ADEV-1585; rows L1, L2 and L9 of astrid-web's `PROJECT_MEMBERSHIP.md`).
//!
//! The server tells a device which lists it has lost as `deletedIds` on its next read. This locks,
//! at the pin and through the commands the shell sends, that the lists, their tasks and the project
//! are then gone from the cache the shell draws from, and that a list the person has a seat of their
//! own on stays.

use std::sync::{Arc, Mutex};

use astrid_core::api::{HttpRequest, HttpResponse, HttpTransport, TransportError};
use astrid_core::app::{App, Config};
use astrid_core::platform::{MemorySecureStore, SystemClock};
use async_trait::async_trait;
use serde_json::{json, Value};

#[derive(Clone, Copy, PartialEq)]
enum Now {
    InTheProject,
    Offline,
    Removed,
}

struct Wire(Arc<Mutex<Now>>);

fn list(id: &str, seats: Value) -> Value {
    json!({
        "id": id, "name": id, "ownerId": "sam", "projectId": "p1", "privacy": "SHARED",
        "listMembers": seats, "updatedAt": "2026-12-30T12:00:00Z",
    })
}

fn task(id: &str, list_id: &str) -> Value {
    json!({
        "id": id, "title": id, "creatorId": "sam", "listIds": [list_id],
        "updatedAt": "2026-12-30T12:00:00Z",
    })
}

#[async_trait]
impl HttpTransport for Wire {
    async fn send(&self, request: HttpRequest) -> Result<HttpResponse, TransportError> {
        let now = *self.0.lock().expect("lock");
        if now == Now::Offline {
            return Err(TransportError::Unreachable("offline".into()));
        }
        let mine = list("own-seat", json!([{ "userId": "me", "role": "member" }]));
        let path = request
            .url
            .trim_start_matches("https://astrid.invalid")
            .split('?')
            .next()
            .unwrap_or_default();
        let (status, body) = match (path, now) {
            ("/api/v1/lists", Now::InTheProject) => (
                200,
                json!({ "lists": [list("through-project", json!([])), mine] }),
            ),
            ("/api/v1/lists", _) => (
                200,
                json!({ "lists": [mine], "deletedIds": ["through-project"] }),
            ),
            ("/api/v1/projects", Now::InTheProject) => (
                200,
                json!({ "projects": [{
                    "id": "p1", "name": "Apollo", "ownerId": "sam",
                    "members": [{ "userId": "me", "role": "member" }],
                }] }),
            ),
            ("/api/v1/projects", _) => (200, json!({ "projects": [] })),
            ("/api/v1/tasks", Now::InTheProject) => (
                200,
                json!({
                    "tasks": [task("lost", "through-project"), task("kept", "own-seat")],
                    "meta": { "total": 2 },
                }),
            ),
            ("/api/v1/tasks", _) => (
                200,
                json!({ "tasks": [], "deletedIds": ["lost"], "meta": { "total": 0 } }),
            ),
            _ => (404, json!({ "error": "no such route" })),
        };
        Ok(HttpResponse {
            status,
            headers: vec![("content-type".into(), "application/json".into())],
            body: body.to_string().into_bytes(),
        })
    }
}

async fn call(app: &App, command: Value) -> Value {
    serde_json::from_str(&app.run_json(&command.to_string()).await).expect("valid JSON")
}

fn cached(app: &App) -> (bool, bool, bool, bool, usize) {
    let store = app.store();
    let list = |id: &str| store.list(id).expect("reads").is_some();
    let task = |id: &str| store.task(id).expect("reads").is_some();
    (
        list("through-project"),
        task("lost"),
        list("own-seat"),
        task("kept"),
        store.projects().expect("reads").len(),
    )
}

#[tokio::test]
async fn task_4842c482_a_person_removed_while_offline_loses_the_projects_lists() {
    let now = Arc::new(Mutex::new(Now::InTheProject));
    let config: Config = serde_json::from_value(json!({
        "cachePath": ":memory:",
        "baseUrl": "https://astrid.invalid",
    }))
    .expect("the shell's config shape");
    let app = App::with_parts(
        &config,
        Arc::new(MemorySecureStore::new()),
        Arc::new(Wire(now.clone())),
        Arc::new(SystemClock),
    )
    .expect("an in-memory cache always opens");
    app.store()
        .set_metadata("account.current-user", r#"{"id":"me","name":"Cathy"}"#)
        .expect("stores");
    let sync = json!({ "kind": "sync" });

    let first = call(&app, sync.clone()).await;
    assert_eq!(cached(&app), (true, true, true, true, 1), "{first}");

    // Removed on another device while this one cannot be told.
    *now.lock().expect("lock") = Now::Offline;
    call(&app, sync.clone()).await;
    assert_eq!(cached(&app), (true, true, true, true, 1));

    *now.lock().expect("lock") = Now::Removed;
    let back = call(&app, sync).await;
    assert_eq!(cached(&app), (false, false, true, true, 0), "{back}");

    let people = call(&app, json!({ "kind": "listMembers", "listId": "own-seat" })).await;
    let roster = &people["value"]["roster"];
    assert_eq!(roster["fromProject"], json!([]), "{people}");
    assert_ne!(roster["leave"], "project", "{people}");
}
