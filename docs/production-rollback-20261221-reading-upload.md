# Production rollback — reading upload, 21 December 2026

Taken before the deploy that lets patients import blood pressure and blood sugar readings from a file or folder. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the app without file and folder import.

| | |
| --- | --- |
| Date | 2026-12-21 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/1d15242680c74054a14ffb26f41979ab` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261221-pre-reading-upload` |
| Image digest | `sha256:3590d3038b3271a05b9ddf4be9a05c2cb9d7efe643aefb47f51cc04668f09b67` |
| linux/amd64 manifest | `sha256:53d358f8826893133438ab54d3fadcf0dcf2c6fc44b9793be5aa9c052e29136d` |
| Git branch | `registration-update-video-instruction-added` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261221-pre-reading-upload"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Wait until the service rollout is `COMPLETED` and the running task reports `HEALTHY`.
